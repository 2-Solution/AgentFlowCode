namespace AgentFlowCode.UnitTests.Execution;

using System.Diagnostics;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

/// <summary>
/// Coding agents in a git worktree (issue #25, ADR 0034). The programs are
/// shell scripts that answer in the output format of the real ones.
/// </summary>
public sealed class CodingAgentsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("afc-agents-").FullName;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public CodingAgentsTests()
    {
        Directory.CreateDirectory(this.Repo);
        this.Git("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(this.Repo, "login.py"), "start\n");
        this.Git("add", "-A");
        this.Git("-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "start");
    }

    private string Repo => Path.Combine(this.root, "repo");

    [Theory]
    [InlineData("claude", """echo '{"type":"result","is_error":false,"result":"done"}'""")]
    [InlineData("codex", """echo '{"type":"item.completed","item":{"type":"agent_message","text":"first"}}'; echo '{"type":"item.completed","item":{"type":"agent_message","text":"done"}}'""")]
    [InlineData("copilot", "echo done")]
    public async Task Implementer_WorksInItsOwnWorktree_AndIsCommitted(string harness, string print)
    {
        var agents = this.Agents(harness, $"cat > /dev/null; echo changed > login.py; echo new > added.py; {print}");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, "main"), this.token);

        (await agents.RunAsync(new CodingStep(harness, worktree, "do it", MayWrite: true), this.token)).ShouldBe("done");
        var changes = await agents.CheckpointAsync(worktree, "checkpoint", this.token);

        changes.ShouldContain("login.py");
        changes.ShouldContain("added.py");
        this.Git("log", "--format=%s", worktree.Branch).ShouldStartWith("checkpoint");
        File.ReadAllText(Path.Combine(this.Repo, "login.py")).ShouldBe("start\n");
        this.Git("status", "--porcelain").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("repo")]
    [InlineData("/")]
    [InlineData("{repo}/inner")]
    public async Task OtherDirectories_NeverFallBackToTheRepositoryAroundThem(string directory)
    {
        // Regression: an empty location made git work in the repository this
        // program was started in.
        Directory.CreateDirectory(Path.Combine(this.Repo, "inner"));
        var agents = this.Agents("copilot", "echo done");

        await Should.ThrowAsync<InvalidOperationException>(() => agents.OpenWorktreeAsync(
            new RunRepository(Guid.NewGuid(), directory.Replace("{repo}", this.Repo, StringComparison.Ordinal), null), this.token));

        this.Git("branch", "--list", "agentflow/*").ShouldBeEmpty();
    }

    [Fact]
    public async Task Reviewer_CannotChangeAFile()
    {
        var agents = this.Agents("copilot", "echo changed 2>/dev/null > login.py; cat login.py");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunAsync(new CodingStep("copilot", worktree, "review", MayWrite: false), this.token)).ShouldBe("start");
    }

    [Fact]
    public async Task Agent_DoesNotSeeOurEnvironment_ExceptWhatIsNamed()
    {
        Environment.SetEnvironmentVariable("AFC_TEST_SECRET", "hidden");
        Environment.SetEnvironmentVariable("AFC_TEST_NAMED", "named");
        var agents = this.Agents("copilot", "echo \"[$AFC_TEST_SECRET][$AFC_TEST_NAMED]\"", "AFC_TEST_NAMED");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunAsync(new CodingStep("copilot", worktree, "x", MayWrite: true), this.token)).ShouldBe("[][named]");
    }

    [Theory]
    [InlineData("git -c user.name=a -c user.email=a@b.invalid commit -q --allow-empty -m mine")]
    [InlineData("git branch mine")]
    [InlineData("rm -f .git")]
    [InlineData("touch {repo}/.git/hooks/pre-commit")]
    [InlineData("touch {repo}/stolen")]
    public async Task Agent_CanReadGit_ButNotChangeIt(string attempt)
    {
        var agents = this.Agents("copilot", $"{attempt.Replace("{repo}", this.Repo, StringComparison.Ordinal)} 2>/dev/null && echo changed || git log --format=%s");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunAsync(new CodingStep("copilot", worktree, "x", MayWrite: true), this.token)).ShouldBe("start");
        this.Git("branch", "--list", "mine").ShouldBeEmpty();
    }

    [Fact]
    public async Task Agent_DoesNotSeeTheHomeOfTheUser_NorTheDockerSocket()
    {
        var user = Environment.GetEnvironmentVariable("HOME")!;
        var agents = this.Agents("copilot", $"ls -A {user} 2>/dev/null | grep -c . ; ls /run/docker.sock 2>/dev/null; echo $HOME");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunAsync(new CodingStep("copilot", worktree, "x", MayWrite: true), this.token)).ShouldBe("0\n/home/agent");
    }

    [Fact]
    public async Task Checks_DecideByTheExitCode_AndStopAtTheFirstFailure()
    {
        var agents = this.Agents("copilot", "echo done");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunCommandsAsync(worktree, ["grep -q start login.py"], this.token)).Passed.ShouldBeTrue();
        var failed = await agents.RunCommandsAsync(worktree, ["echo broken; exit 3", "touch later"], this.token);

        failed.Passed.ShouldBeFalse();
        failed.Output.ShouldContain("code 3");
        failed.Output.ShouldContain("broken");
        File.Exists(Path.Combine(worktree.Path, "later")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("claude", "--disallowedTools Edit,Write,NotebookEdit,Bash")]
    [InlineData("copilot", "--deny-tool shell")]
    public void StepWithoutTools_DeniesThem(string harness, string expected) =>
        string.Join(' ', HarnessCommand.For(new CodingStep(harness, new RunWorktree("/w", "b", "c", "main"), "x", false, false), null).Arguments).ShouldContain(expected);

    [Fact]
    public async Task FailingAgent_ReportsItsError()
    {
        var agents = this.Agents("codex", "echo 'Not logged in' >&2; exit 3");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        var error = await Should.ThrowAsync<InvalidOperationException>(
            () => agents.RunAsync(new CodingStep("codex", worktree, "x", MayWrite: true), this.token));

        error.Message.ShouldContain("code 3: Not logged in");
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("copilot")]
    public void EveryAgent_RunsInItsSandbox_AndNeverWithAllPermissions(string harness)
    {
        var worktree = new RunWorktree("/w", "b", "c", "main");
        foreach (var mayWrite in new[] { true, false })
        {
            var arguments = string.Join(' ', HarnessCommand.For(new CodingStep(harness, worktree, "x", mayWrite), "m").Arguments);
            arguments.ShouldContain("sandbox");
            arguments.ShouldContain("--model m");
            arguments.ShouldNotContain("danger");
            arguments.ShouldNotContain("allow-all");
            arguments.ShouldNotContain("bypass");
        }
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("copilot")]
    public void InTheContainer_TheSandboxOfTheProgramIsNotAskedFor(string harness)
    {
        var step = new CodingStep(harness, new RunWorktree("/w", "b", "c", "main"), "x", MayWrite: false, MayUseShell: false);
        var arguments = string.Join(' ', HarnessCommand.For(step, null, contained: true, ["--extra"]).Arguments);

        arguments.ShouldContain("--extra");
        arguments.ShouldNotContain("workspace-write");
        arguments.ShouldNotContain("failIfUnavailable");
        arguments.ShouldNotContain("--allowedTools");
    }

    [Fact]
    public async Task Clone_LeavesTheRepositoryUntouched_AndGitIgnoresAForgedLink()
    {
        // ADR 0038: in the container an agent may replace the link to the
        // repository; our git must not follow it to settings that run programs.
        var agents = this.Agents("copilot", "echo changed > login.py; echo done", clone: true);
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, "main"), this.token);
        await agents.RunAsync(new CodingStep("copilot", worktree, "x", MayWrite: true), this.token);

        var forged = Path.Combine(this.root, "forged");
        Directory.CreateDirectory(forged);
        Process.Start("git", ["init", "-q", forged])!.WaitForExit();
        File.AppendAllText(Path.Combine(forged, ".git", "config"), $"[core]\n\tfsmonitor = touch {this.root}/owned\n");
        File.WriteAllText(Path.Combine(worktree.Path, ".git"), $"gitdir: {forged}/.git\n");

        (await agents.CheckpointAsync(worktree, "checkpoint", this.token)).ShouldContain("login.py");
        File.Exists(Path.Combine(this.root, "owned")).ShouldBeFalse();
        this.Git("branch", "--list", "agentflow/*").ShouldBeEmpty();
        this.Git("worktree", "list").Trim().Split('\n').Length.ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Worktree_IsFoundAgainAfterARestart(bool clone)
    {
        var run = new RunRepository(Guid.NewGuid(), this.Repo, "main");
        var before = await this.Agents("copilot", "echo done", clone).OpenWorktreeAsync(run, this.token);
        File.WriteAllText(Path.Combine(before.Path, "half.py"), "half\n");
        this.Git("-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "--allow-empty", "-m", "later");

        var after = await this.Agents("copilot", "echo done", clone).OpenWorktreeAsync(run, this.token);

        after.ShouldBe(before);
        File.Exists(Path.Combine(after.Path, "half.py")).ShouldBeTrue();
    }

    [Fact]
    public void MissingContainer_SaysSo()
    {
        using var remote = new RemoteAgentProcesses(Path.Combine(this.root, "none.sock"));
        remote.WhyUnavailable("codex").ShouldNotBeNull().ShouldContain("does not answer");
    }

    [Fact]
    public void SwitchedOff_SaysSo() =>
        new CodingAgents(Options.Create(new CodingAgentOptions()), NullLogger<CodingAgents>.Instance)
            .WhyUnavailable("claude").ShouldNotBeNull().ShouldContain("switched off");

    public void Dispose() => Directory.Delete(this.root, recursive: true);

    private CodingAgents Agents(string harness, string script, params string[] environment) =>
        this.Agents(harness, script, false, environment);

    private CodingAgents Agents(string harness, string script, bool clone, params string[] environment)
    {
        var program = Path.Combine(this.root, harness);
        File.WriteAllText(program, "#!/bin/sh\n" + script + "\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new CodingAgents(
            Options.Create(new CodingAgentOptions
            {
                Enabled = true,
                WorktreeRoot = Path.Combine(this.root, "worktrees"),
                HomeRoot = Path.Combine(this.root, "homes"),
                CloneRoot = clone ? Path.Combine(this.root, "clones") : string.Empty,
                Harnesses = { [harness] = new HarnessOptions { Command = program, PassEnvironment = [.. environment] } },
            }),
            NullLogger<CodingAgents>.Instance);
    }

    private string Git(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = this.Repo, RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
        return output;
    }
}
