namespace AgentFlowCode.UnitTests.Execution;

using System.Diagnostics;
using System.Text.Json;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;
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
    [InlineData("opencode", """echo '{"type":"step_start"}'; echo '{"type":"text","part":{"text":"first"}}'; echo '{"type":"step_start"}'; echo '{"type":"text","part":{"text":"done"}}'""")]
    public async Task Implementer_WorksInItsOwnWorktree_AndIsCommitted(string harness, string print)
    {
        NeedsLinux();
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
    public async Task Change_IsReadLineByLine_AndLookingMakesNoWorktree()
    {
        var agents = this.Agents("copilot", "echo done");
        var run = new RunRepository(Guid.NewGuid(), this.Repo, "main");
        (await agents.ChangeOfAsync(run, this.token)).ShouldBeNull();
        this.Git("branch", "--list", "agentflow/*").ShouldBeEmpty();

        var worktree = await agents.OpenWorktreeAsync(run, this.token);
        await File.WriteAllTextAsync(Path.Combine(worktree.Path, "login.py"), "start\nmore\n", this.token);

        var change = (await agents.ChangeOfAsync(run, this.token)).ShouldNotBeNull();
        change.Branch.ShouldBe(worktree.Branch);
        var file = change.Files.ShouldHaveSingleItem();
        (file.Path, file.State, file.AddedLines, file.RemovedLines).ShouldBe(("login.py", CodeFile.Changed, 1, 0));
        file.Lines.Last().ShouldBe(new CodeLine('+', null, 2, "more"));
    }

    [Fact]
    public async Task Reviewer_CannotChangeAFile()
    {
        NeedsLinux();
        var agents = this.Agents("copilot", "echo changed 2>/dev/null > login.py; cat login.py");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunAsync(new CodingStep("copilot", worktree, "review", MayWrite: false), this.token)).ShouldBe("start");
    }

    [Fact]
    public async Task Agent_DoesNotSeeOurEnvironment_ExceptWhatIsNamed()
    {
        NeedsLinux();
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
        NeedsLinux();
        var agents = this.Agents("copilot", $"{attempt.Replace("{repo}", this.Repo, StringComparison.Ordinal)} 2>/dev/null && echo changed || git log --format=%s");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);

        (await agents.RunAsync(new CodingStep("copilot", worktree, "x", MayWrite: true), this.token)).ShouldBe("start");
        this.Git("branch", "--list", "mine").ShouldBeEmpty();
    }

    [Fact]
    public async Task Agent_DoesNotSeeTheHomeOfTheUser_NorTheDockerSocket()
    {
        NeedsLinux();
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

    [Theory]
    [InlineData(true, true, "base write shell")]
    [InlineData(true, false, "base write")]
    [InlineData(false, true, "base shell")]
    [InlineData(false, false, "base")]
    public void Gemini_GetsOnlyThePoliciesOfItsStep(bool mayWrite, bool mayUseShell, string expected)
    {
        var command = HarnessCommand.For(Step("gemini", mayWrite, mayUseShell), "m", contained: true);
        var arguments = command.Arguments;

        string.Join(' ', arguments.Select((a, i) => i > 0 && arguments[i - 1] == "--admin-policy" ? Path.GetFileNameWithoutExtension(a) : null).Where(a => a is not null)).ShouldBe(expected);
        arguments.ShouldNotContain("--yolo");
        arguments.ShouldNotContain("--approval-mode");
        string.Join(' ', arguments).ShouldContain("--extensions none --allowed-mcp-server-names agentflowcode-none");
        command.Environment["GEMINI_CLI_SYSTEM_SETTINGS_PATH"].ShouldBe($"{GeminiCommand.Directory}/settings.json");
        command.StandardInput.ShouldBe("x");
    }

    [Fact]
    public void GeminiPolicies_DenyAllFirst_AndLetAnAllowedShellRedirect()
    {
        // Regression: an allowed "echo x > file" was denied, because nobody is there to confirm the redirection.
        var directory = Path.Combine(RepositoryRoot(), "docker", "agents", "gemini");
        File.ReadAllText(Path.Combine(directory, "base.toml")).ShouldContain("toolName = \"*\"\ndecision = \"deny\"");
        foreach (var (file, tool) in new[] { ("base", "run_shell_command"), ("base", "write_file"), ("write", "run_shell_command"), ("shell", "write_file") })
        {
            File.ReadAllText(Path.Combine(directory, $"{file}.toml")).ShouldNotContain(tool);
        }

        var shell = File.ReadAllText(Path.Combine(directory, "shell.toml"));
        shell.ShouldContain("allowRedirection = true");
        shell.ShouldContain("allowCommandSubstitution = true");
        File.ReadAllText(Path.Combine(directory, "settings.json")).ShouldContain("\"hooksConfig\": { \"enabled\": false }");
    }

    [Theory]
    [InlineData("""{"response":"done","stats":{}}""", "done")]
    [InlineData("a warning\n{\"response\":\"done\"}", "done")]
    public void Gemini_AnswerIsTheResponse(string output, string expected) =>
        HarnessCommand.For(Step("gemini", false, false), null).ReadAnswer(output).ShouldBe(expected);

    [Fact]
    public void Gemini_ErrorIsReported() =>
        Should.Throw<InvalidOperationException>(() => HarnessCommand.For(Step("gemini", false, false), null).ReadAnswer("""{"error":{"message":"quota"}}"""))
            .Message.ShouldContain("quota");

    [Fact]
    public void Gemini_NeedsTheContainer()
    {
        NeedsLinux();
        this.Agents("gemini", "echo").WhyUnavailable("gemini").ShouldNotBeNull().ShouldContain("only in the container");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void OpenCode_GetsOnlyTheToolsOfItsStep(bool mayWrite, bool mayUseShell)
    {
        var command = HarnessCommand.For(Step("opencode", mayWrite, mayUseShell), "maker/m");
        using var settings = JsonDocument.Parse(command.Environment["OPENCODE_CONFIG_CONTENT"]);
        var root = settings.RootElement;

        foreach (var permission in new[] { root.GetProperty("permission"), root.GetProperty("agent").GetProperty("build").GetProperty("permission") })
        {
            permission.EnumerateObject().First().ToString().ShouldBe("\"*\":\"deny\""); // The last match counts.
            permission.GetProperty("edit").GetString().ShouldBe(mayWrite ? "allow" : "deny");
            permission.GetProperty("bash").GetString().ShouldBe(mayUseShell ? "allow" : "deny");
        }

        root.GetProperty("share").GetString().ShouldBe("disabled");
        root.GetProperty("autoupdate").GetBoolean().ShouldBeFalse();
        root.GetProperty("enabled_providers").ToString().ShouldBe("[\"maker\"]");
        root.GetProperty("disabled_providers").ToString().ShouldBe("[\"opencode\"]");
        command.Environment["OPENCODE_DISABLE_PROJECT_CONFIG"].ShouldBe("1");
        string.Join(' ', command.Arguments).ShouldBe("run --format json --pure --agent build --model maker/m");
    }

    [Theory]
    [InlineData("claude", "ANTHROPIC_BASE_URL", "http://engine:8080", "ANTHROPIC_AUTH_TOKEN")]
    [InlineData("copilot", "COPILOT_PROVIDER_BASE_URL", "http://engine:8080/v1", "COPILOT_PROVIDER_API_KEY")]
    [InlineData("gemini", "GOOGLE_GEMINI_BASE_URL", "http://engine:8080", "GEMINI_API_KEY")]
    public void Agent_OnAnEndpoint_NeedsNoAccount(string harness, string variable, string address, string key)
    {
        var command = HarnessCommand.For(Step(harness, false, false), "coder", contained: true, server: new OwnServer("http://engine:8080/v1", "SOME_KEY"));
        command.Environment[variable].ShouldBe(address);
        command.Secrets[key].ShouldBe("SOME_KEY"); // The name; the value is put in where the program starts.

        // Without a key it is still set: otherwise the program would send its own sign-in there.
        HarnessCommand.For(Step(harness, false, false), "coder", contained: true, server: new OwnServer("http://engine:8080/v1", null)).Secrets.ShouldContainKey(key);
        HarnessCommand.For(Step(harness, false, false), "coder", contained: true).Environment.ShouldNotContainKey(variable);
    }

    [Fact]
    public void Codex_OnAnEndpoint_ReadsTheKeyByItsName()
    {
        var arguments = string.Join(' ', HarnessCommand.For(Step("codex", false, false), "coder", server: new OwnServer("http://engine:8080/v1", "SOME_KEY")).Arguments);
        arguments.ShouldContain("""model_providers.own.base_url="http://engine:8080/v1" """.Trim());
        arguments.ShouldContain("""model_providers.own.env_key="SOME_KEY" """.Trim());
    }

    [Fact]
    public void KeysOfAProvider_NeverGoToAnEndpoint()
    {
        var entry = new HarnessOptions { Command = "/bin/true", Model = "old", PassEnvironment = ["MAKER_KEY", "OTHER"], KeyVariables = ["MAKER_KEY"], Arguments = ["--provider", "maker"] };

        var endpoint = LocalAgentProcesses.With(entry, new AgentConnection(AccessBy.Endpoint, "m", "http://engine/v1/", "SOME_KEY"));
        endpoint.PassEnvironment.ShouldBeEmpty();
        endpoint.Arguments.ShouldBeEmpty();
        (endpoint.BaseUrl, endpoint.BaseUrlKeyVariable, endpoint.Model).ShouldBe(("http://engine/v1", "SOME_KEY", "m"));

        LocalAgentProcesses.With(entry, new AgentConnection(AccessBy.Subscription, null, null, null)).PassEnvironment.ShouldBe(["OTHER"]);
        LocalAgentProcesses.With(entry, new AgentConnection(AccessBy.ApiKey, null, null, null)).PassEnvironment.ShouldBe(["MAKER_KEY", "OTHER"]);
        LocalAgentProcesses.With(entry, null).ShouldBeSameAs(entry);
    }

    [Fact]
    public void OpenCode_OnItsOwnServer_GetsTheNameOfTheKey_NotTheKey()
    {
        var command = HarnessCommand.For(Step("opencode", false, false), "team/coder", server: new OwnServer("http://engine:8080/v1", "SOME_KEY"));
        using var settings = JsonDocument.Parse(command.Environment["OPENCODE_CONFIG_CONTENT"]);
        var own = settings.RootElement.GetProperty("provider").GetProperty("own");

        command.Arguments.ShouldContain("own/team/coder");
        own.GetProperty("options").GetProperty("baseURL").GetString().ShouldBe("http://engine:8080/v1");
        own.GetProperty("options").GetProperty("apiKey").GetString().ShouldBe("{env:SOME_KEY}");
        own.GetProperty("models").TryGetProperty("team/coder", out _).ShouldBeTrue();
        settings.RootElement.GetProperty("enabled_providers").ToString().ShouldBe("[\"own\"]");
    }

    [Theory]
    [InlineData(null, null, "no model")]
    [InlineData("", "http://engine/v1", "no model")]
    [InlineData("coder", null, "provider in front")]
    [InlineData("coder", "http://engine/v1", null)]
    [InlineData("maker/m", "", null)]
    public void OpenCode_NeverChoosesAModelItself(string? model, string? server, string? problem)
    {
        // Without a model it would take a free one hosted by its makers.
        var reason = OpenCodeCommand.WhyUnavailable(new HarnessOptions { Model = model, BaseUrl = server });
        if (problem is null)
        {
            reason.ShouldBeNull();
        }
        else
        {
            reason.ShouldNotBeNull().ShouldContain(problem);
        }
    }

    [Fact]
    public void OpenCode_AFolderWeMayNotRead_IsNoFolderWithoutPlugins()
    {
        NeedsLinux();
        // Regression: after the runs were separated, "may not look" read as "no plugin".
        var worktree = Directory.CreateTempSubdirectory().FullName;
        var hidden = Directory.CreateDirectory(Path.Combine(worktree, ".opencode")).FullName;
        File.SetUnixFileMode(hidden, UnixFileMode.None);
        try
        {
            Should.Throw<UnauthorizedAccessException>(() => OpenCodeCommand.PluginIn(worktree));
        }
        finally
        {
            File.SetUnixFileMode(hidden, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            OwnFiles.DeleteFolder(worktree);
        }
    }

    [Theory]
    [InlineData(".opencode/plugin/a.js", "x", true)]
    [InlineData(".opencode/plugins/a.ts", "x", true)]
    [InlineData("opencode.json", """{"plugin":["./a.js"]}""", true)]
    [InlineData(".opencode/opencode.jsonc", """{"\u0070lugins":["./a.js"]}""", true)]
    [InlineData("opencode.json", "{ broken", true)]
    [InlineData("opencode.jsonc", "{ // comment\n\"theme\":\"x\",}", false)]
    public async Task OpenCode_RunsNoPluginOfTheRepository_ForAStepWithoutShell(string file, string text, bool refused)
    {
        NeedsLinux();
        // Regression: version 1.19.6 runs them even with --pure.
        var agents = this.Agents("opencode", """cat > /dev/null; echo '{"type":"text","part":{"text":"done"}}'""");
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, null), this.token);
        var path = Path.Combine(worktree.Path, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, this.token);

        var step = new CodingStep("opencode", worktree, "x", MayWrite: false, MayUseShell: false);
        if (refused)
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => agents.RunAsync(step, this.token))).Message.ShouldContain("plugins");
        }
        else
        {
            (await agents.RunAsync(step, this.token)).ShouldBe("done");
        }

        (await agents.RunAsync(step with { MayUseShell = true }, this.token)).ShouldBe("done");
    }

    [Fact]
    public void OpenCode_ErrorIsReported() =>
        Should.Throw<InvalidOperationException>(() => HarnessCommand.For(Step("opencode", false, false), null)
                .ReadAnswer("""{"type":"text","part":{"text":"I start"}}""" + "\n" + """{"type":"error","error":{"data":{"message":"no credit"}}}"""))
            .Message.ShouldContain("no credit");

    [Fact]
    public async Task OwnServer_CountsAsSignedIn()
    {
        var options = new CodingAgentOptions { LoginProgram = "/none", Harnesses = { ["opencode"] = new HarnessOptions { BaseUrl = "http://engine/v1" } } };
        (await new LocalAgentProcesses(options).SignInsAsync(this.token))["opencode"].ShouldBe(["own server"]);
    }

    private static CodingStep Step(string harness, bool mayWrite, bool mayUseShell) =>
        new(harness, new RunWorktree("/w", "b", "c", "main"), "x", mayWrite, mayUseShell);

    private static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", ".."));

    [Fact]
    public async Task FailingAgent_ReportsItsError()
    {
        NeedsLinux();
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
        NeedsLinux();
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
    public async Task Packages_ComeTogether_AndACollisionChangesNothing(bool clone)
    {
        // ADR 0048: two packages at the same time, the third one collides.
        var agents = this.Agents("copilot", "cat > /dev/null; echo done", clone);
        var run = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, "main"), this.token);
        var trees = new List<RunWorktree>();
        foreach (var (number, file) in new[] { (1, "login.py"), (2, "b.py"), (3, "login.py") })
        {
            var tree = await agents.OpenPackageAsync(run, number, this.token);
            Path.GetDirectoryName(tree.Path).ShouldBe(Path.GetDirectoryName(run.Path)); // The agent container takes no other place.
            File.WriteAllText(Path.Combine(tree.Path, file), $"{number}\n");
            await agents.CheckpointAsync(tree, $"p{number}", this.token);
            trees.Add(tree);
        }

        (await agents.TakeOverAsync(run, trees[0], "p1", this.token)).ShouldBeTrue();
        (await agents.TakeOverAsync(run, trees[1], "p2", this.token)).ShouldBeTrue();
        var head = await agents.HeadAsync(run, this.token);
        (await agents.TakeOverAsync(run, trees[2], "p3", this.token)).ShouldBeFalse();

        (await agents.HeadAsync(run, this.token)).ShouldBe(head);
        File.ReadAllText(Path.Combine(run.Path, "login.py")).ShouldBe("1\n");
        File.ReadAllText(Path.Combine(run.Path, "b.py")).ShouldBe("2\n");

        await agents.OpenPackageAsync(run, 3, this.token); // Left over by an interrupted step.
        foreach (var tree in trees)
        {
            await agents.RemovePackageAsync(run, tree, this.token);
            Directory.Exists(tree.Path).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task SignIns_TellSubscriptionKeyAndMissingProgram()
    {
        NeedsLinux();
        var login = Path.Combine(this.root, "agent-login");
        File.WriteAllText(login, "#!/bin/sh\necho 'claude: signed in'\necho 'codex: not signed in'\n");
        File.SetUnixFileMode(login, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var claude = Path.Combine(this.root, "claude");
        File.WriteAllText(claude, "#!/bin/sh\n");
        File.SetUnixFileMode(claude, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var agents = new CodingAgents(
            Options.Create(new CodingAgentOptions
            {
                Enabled = true,
                LoginProgram = login,
                WorktreeRoot = Path.Combine(this.root, "worktrees"),
                HomeRoot = Path.Combine(this.root, "homes"),
                Harnesses = { ["claude"] = new HarnessOptions { Command = claude }, ["codex"] = new HarnessOptions { Command = claude } },
            }),
            NullLogger<CodingAgents>.Instance);

        var all = await agents.SignInsAsync(this.token);

        all.Single(a => a.Harness == "claude").By.ShouldBe("subscription");
        all.Single(a => a.Harness == "codex").ShouldSatisfyAllConditions(a => a.Problem.ShouldBeNull(), a => a.By.ShouldBeNull());
        all.Single(a => a.Harness == "copilot").Problem.ShouldNotBeNull();

        // Regression: the key of another provider is not a sign-in.
        Environment.SetEnvironmentVariable("AFC_TEST_KEY", "k");
        var options = new CodingAgentOptions { LoginProgram = login, Harnesses = { ["codex"] = new HarnessOptions { PassEnvironment = ["AFC_TEST_KEY"] } } };
        (await new LocalAgentProcesses(options).SignInsAsync(this.token)).ShouldNotContainKey("codex");
        options.Harnesses["codex"].KeyVariables = ["AFC_TEST_KEY"];
        (await new LocalAgentProcesses(options).SignInsAsync(this.token))["codex"].ShouldBe(["API key"]);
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
    public async Task CopyOfARun_ShowsNothingOfAnotherRun()
    {
        var agents = this.Agents("copilot", "echo done", clone: true);
        var one = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, "main"), this.token);
        File.WriteAllText(Path.Combine(one.Path, "secret.txt"), "secret\n");
        await agents.CheckpointAsync(one, "secret", this.token);
        var commit = await agents.HeadAsync(one, this.token);

        var two = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), this.Repo, "main"), this.token);

        (await CodingAgents.GitAsync(two, null, this.token, "worktree", "list")).ShouldNotContain(Path.GetFileName(one.Path));
        (await CodingAgents.GitAsync(two, null, this.token, "for-each-ref")).ShouldNotContain(Path.GetFileName(one.Path));
        (await CodingAgents.GitAsync(two, null, this.token, "cat-file", "--batch-all-objects", "--batch-check")).ShouldNotContain(commit);
    }

    [Fact]
    public async Task WorktreeOfTheSharedCopy_MovesToACopyOfItsOwn()
    {
        // The layout before ADR 0050, in the middle of a step and with a package left over.
        var run = new RunRepository(Guid.NewGuid(), this.Repo, "main");
        var name = run.RunId.ToString("N")[..12];
        var path = Path.Combine(this.root, "worktrees", name);
        var key = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(this.Repo)))[..16];
        var shared = Path.Combine(this.root, "clones", $"{key}.git");
        var start = this.Git("rev-parse", "main").Trim();
        this.Git("clone", "-q", "--bare", this.Repo, shared);
        this.Git("-C", shared, "worktree", "add", "-q", "-b", $"agentflow/{name}", path, start);
        this.Git("-C", shared, "update-ref", $"refs/agentflow-base/{name}", start);
        this.Git("-C", shared, "worktree", "add", "-q", "-b", $"agentflow/{name}-p1", $"{path}-p1", start);
        this.Git("-C", shared, "branch", "agentflow/other", start);
        File.WriteAllText(Path.Combine(path, "done.txt"), "done\n");
        this.Git("-C", path, "add", "-A");
        this.Git("-C", path, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "first step");
        File.WriteAllText(Path.Combine(path, "half.txt"), "half\n");
        this.Git("-C", path, "add", "half.txt");
        var agents = this.Agents("copilot", "echo done", clone: true);

        var tree = await agents.OpenWorktreeAsync(run, this.token);

        tree.BaseCommit.ShouldBe(start);
        tree.GitDirectory.ShouldBe(Path.Combine(this.root, "clones", $"{name}.git", "worktrees", name));
        Directory.Exists($"{path}-p1").ShouldBeFalse();
        (await CodingAgents.GitAsync(tree, null, this.token, "for-each-ref")).ShouldNotContain("agentflow/other");
        (await agents.CheckpointAsync(tree, "second step", this.token)).ShouldContain("half.txt");
        (await CodingAgents.GitAsync(tree, null, this.token, "log", "--format=%s", $"{start}..HEAD")).ShouldBe("second step\nfirst step\n");
        this.Git("-C", path, "status", "--porcelain").ShouldBeEmpty();
        (await this.Agents("copilot", "echo done", clone: true).OpenWorktreeAsync(run, this.token)).ShouldBe(tree);
    }

    [Fact]
    public async Task Gate_LetsOnlyTheGroupsOfItsRunIn()
    {
        Assert.SkipUnless(File.Exists("/usr/bin/setfacl"), "needs the package acl");
        var trees = Directory.CreateDirectory(Path.Combine(this.root, "gates")).FullName;
        var tree = Directory.CreateDirectory(Path.Combine(trees, "0123456789ab")).FullName;

        RunGate.Close(trees).ShouldBeEmpty();
        File.GetUnixFileMode(trees).ShouldBe((UnixFileMode)Convert.ToInt32("711", 8));
        File.GetUnixFileMode(tree).ShouldBe((UnixFileMode)Convert.ToInt32("700", 8));
        await RunGate.OpenAsync(tree, RunGate.ReadGroup(tree), RunGate.WriteGroup(tree), this.token);

        var list = (await ProcessRunner.RunAsync("/usr/bin/getfacl", ["-cnp", tree], "/", null, [], this.token)).Output;
        list.ShouldContain("group::---");
        list.ShouldContain("other::---");
        list.ShouldContain($"group:{RunGate.ReadGroup(tree)}:r-x");
        list.ShouldContain($"group:{RunGate.WriteGroup(tree)}:rwx");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Identity_GivesAReaderNoGroupThatMayWrite(bool write)
    {
        var request = new AgentRequest("/work/trees/0123456789ab", "/work/repos/0123456789ab.git", null, "x", write, true);
        var identity = LocalAgentProcesses.Identity(request, 1704, 1700);

        identity.ShouldContain($"--regid={RunGate.ReadGroup(request.Worktree)}");
        var groups = identity.Single(a => a.StartsWith("--groups=", StringComparison.Ordinal))[9..].Split(',').Select(int.Parse);
        groups.ShouldBe(write
            ? [RunGate.ReadGroup(request.GitDirectory), RunGate.WriteGroup(request.Worktree), 1700]
            : [RunGate.ReadGroup(request.GitDirectory)]);
        RunGate.ReadGroup("/work/trees/0123456789ab-p1").ShouldNotBe(RunGate.ReadGroup(request.Worktree));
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

    public void Dispose() => OwnFiles.DeleteFolder(this.root);

    private static void NeedsLinux() =>
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the agents of this test are shell scripts in the sandbox of Linux");

    private CodingAgents Agents(string harness, string script, params string[] environment) =>
        this.Agents(harness, script, false, environment);

    private CodingAgents Agents(string harness, string script, bool clone, params string[] environment)
    {
        var program = Path.Combine(this.root, harness);
        File.WriteAllText(program, "#!/bin/sh\n" + script + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return new CodingAgents(
            Options.Create(new CodingAgentOptions
            {
                Enabled = true,
                WorktreeRoot = Path.Combine(this.root, "worktrees"),
                HomeRoot = Path.Combine(this.root, "homes"),
                CloneRoot = clone ? Path.Combine(this.root, "clones") : string.Empty,
                Harnesses = { [harness] = new HarnessOptions { Command = program, PassEnvironment = [.. environment], Model = harness == CodingHarness.OpenCode ? "maker/m" : null } },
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
