namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Infrastructure.Agents;
using Shouldly;
using Xunit;

/// <summary>Signing agents in and allowing hosts on the page (issue #65, ADR 0072).</summary>
public sealed class AgentLoginTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("afc-login-").FullName;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(this.directory, recursive: true);

    [Theory]
    [InlineData("http://llm.lan:8080/v1", "http llm.lan 8080")]
    [InlineData("https://LLM.example.org/v1", "https llm.example.org 443")]
    [InlineData("http://192.168.1.20:11434", "http 192.168.1.20 11434")]
    [InlineData("http://localhost:5100", null)]
    [InlineData("http://127.0.0.1:5100", null)]
    [InlineData("http://127.1:5100", null)]
    [InlineData("http://2130706433:5100", null)]
    [InlineData("http://0.0.0.0:5100", null)]
    [InlineData("http://169.254.169.254/latest", null)]
    [InlineData("http://metadata.google.internal", null)]
    [InlineData("http://[::1]:5100", null)]
    [InlineData("ftp://llm.lan", null)]
    [InlineData("https://ada:secret@llm.lan", null)]
    [InlineData("http://a_b.lan", null)]
    [InlineData("llm.lan", null)]
    public void OnlyAWholeAddressOfAnotherMachine_CanBeAllowed(string address, string? line) => AgentHost.Of(address)?.ToString().ShouldBe(line);

    [Fact]
    public void TheFileIsTheList()
    {
        var hosts = new AgentHosts(new CodingAgentOptions { HostsFile = Path.Combine(this.directory, "hosts.txt") });
        hosts.Allow(AgentHost.Of("http://llm.lan:8080")!);
        hosts.Allow(AgentHost.Of("http://llm.lan:8080/v1")!);
        hosts.Allow(AgentHost.Of("https://b.lan")!);
        File.ReadAllLines(Path.Combine(this.directory, "hosts.txt")).ShouldBe(["http llm.lan 8080", "https b.lan 443"]);
        hosts.Remove(AgentHost.Of("http://llm.lan:8080")!);
        hosts.List().ShouldBe([new AgentHost("https", "b.lan", 443)]);
        new AgentHosts(new CodingAgentOptions()).IsManaged.ShouldBeFalse();
    }

    [Fact]
    public void WhatATerminalGets_BecomesTextAndLinks()
    {
        var text = LocalAgentLogins.Clean("\u001b[2J\u001b[1;32mWelcome\u001b[0m\r\n│ Open \u001b]8;;https://a.org/x\u0007https://a.org/login?code=1&b=2\u001b]8;;\u0007. │\r\nWelcome\r\n\u0007");
        text.ShouldBe("Welcome\nOpen https://a.org/login?code=1&b=2.");
        LocalAgentLogins.LinksIn(text + " http://plain.org javascript:alert(1)").ShouldBe(["https://a.org/login?code=1&b=2"]);
    }

    [Fact]
    public async Task ASignIn_ShowsItsLink_TakesTheCode_AndNeverShowsIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists("/usr/bin/script"), "Needs a terminal of Linux.");
        using var logins = this.Logins("""
            [ "$1" = status ] && exit 0
            echo "Visit https://a.org/$(printf 'x%.0s' $(seq 200))"
            read -r code; echo "got $code for $1"
            """);

        (await logins.StartAsync("opencode", this.token)).ShouldBeNull();
        (await logins.ReadAsync("claude", this.token)).ShouldBeNull();
        (await logins.StartAsync("claude", this.token)).ShouldNotBeNull().IsRunning.ShouldBeTrue();
        var asked = await this.UntilAsync(logins, l => l.Links.Count > 0);
        asked.Links.ShouldHaveSingleItem().Length.ShouldBe("https://a.org/".Length + 200); // Not broken at the end of a line.
        await logins.WriteAsync("claude", "the-code", this.token);
        var ended = await this.UntilAsync(logins, l => !l.IsRunning && l.Text.Contains("got", StringComparison.Ordinal));
        ended.Text.ShouldContain("got *** for claude");
        ended.Text.ShouldNotContain("the-code");
    }

    [Fact]
    public async Task ASignInNobodyFinishes_IsEnded()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists("/usr/bin/script"), "Needs a terminal of Linux.");
        using var logins = this.Logins("[ \"$1\" = status ] && exit 0\necho waiting; sleep 60", TimeSpan.FromSeconds(1));
        await logins.StartAsync("codex", this.token);
        (await this.UntilAsync(logins, l => !l.IsRunning, "codex")).Text.ShouldContain("waiting");
        await logins.StopAsync("codex", this.token);
        (await logins.ReadAsync("codex", this.token)).ShouldBeNull();
    }

    private LocalAgentLogins Logins(string script, TimeSpan? limit = null)
    {
        var program = Path.Combine(this.directory, "login");
        File.WriteAllText(program, "#!/bin/sh\n" + script.ReplaceLineEndings("\n") + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var options = new CodingAgentOptions { LoginProgram = program };
        return new LocalAgentLogins(options, new LocalAgentProcesses(options), limit);
    }

    private async Task<AgentLogin> UntilAsync(LocalAgentLogins logins, Func<AgentLogin, bool> isSo, string harness = "claude")
    {
        for (var i = 0; i < 100; i++)
        {
            if (await logins.ReadAsync(harness, this.token) is { } login && isSo(login))
            {
                return login;
            }

            await Task.Delay(100, this.token);
        }

        throw new TimeoutException((await logins.ReadAsync(harness, this.token))?.Text);
    }
}
