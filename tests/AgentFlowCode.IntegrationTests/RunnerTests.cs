namespace AgentFlowCode.IntegrationTests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using AgentFlowCode.Infrastructure.Distribution;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

/// <summary>
/// Runners of their own (ADR 0060): the real control, and the real runner with a
/// place of its own for the code. Only the coding agent is a function.
/// </summary>
public sealed class RunnerTests : IAsyncDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("afc-runner-").FullName;
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly WebApplicationFactory<Api.Program> control;
    private readonly List<RunnerService> runners = [];
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient api;

    public RunnerTests()
    {
        Directory.CreateDirectory(this.Repo);
        this.Git("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(this.Repo, "login.py"), "start\n");
        File.WriteAllText(Path.Combine(this.Repo, "old.py"), "old\n");
        File.WriteAllText(Path.Combine(this.Repo, ".gitignore"), "bin/\n");
        this.Git("add", "-A");
        this.Git("-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "start");
        // The control has no agents itself, so each step needs a runner.
        this.control = this.factory.WithWebHostBuilder(b => b
            .UseSetting("CodingAgents:Enabled", "true")
            .UseSetting("CodingAgents:WorktreeRoot", Path.Combine(this.root, "trees"))
            .UseSetting("CodingAgents:CloneRoot", Path.Combine(this.root, "clones"))
            .UseSetting("CodingAgents:HomeRoot", Path.Combine(this.root, "homes"))
            .UseSetting("CodingAgents:BuiltIn", "false")
            .UseSetting("Filesystem:Root", this.root));
        this.api = this.control.CreateClient();
    }

    private string Repo => Path.Combine(this.root, "repo");

    public async ValueTask DisposeAsync()
    {
        foreach (var runner in this.runners)
        {
            await runner.StopAsync(CancellationToken.None);
            runner.Dispose();
        }

        this.api.Dispose();
        await this.control.DisposeAsync();
        await this.factory.DisposeAsync();
        OwnFiles.DeleteFolder(this.root);
    }

    [Fact]
    public async Task AStep_IsDoneElsewhere_AndOnlyWhatItChangedComesBack()
    {
        string? seen = null, there = null;
        await this.StartAsync("one", request =>
        {
            there = request.Worktree;
            seen = string.Join('|', Directory.GetFiles(request.Worktree).Select(Path.GetFileName).Where(f => f != ".git").Order()) + "|" + File.ReadAllText(Path.Combine(request.Worktree, "login.py")).Trim();
            File.WriteAllText(Path.Combine(request.Worktree, "login.py"), "changed there\n");
            File.WriteAllBytes(Path.Combine(request.Worktree, "image.bin"), [0, 1, 255, 0]);
            File.Delete(Path.Combine(request.Worktree, "notes.txt"));
            Directory.CreateDirectory(Path.Combine(request.Worktree, "bin"));
            File.AppendAllText(Path.Combine(request.Worktree, "bin", "built"), "x");
            return "done";
        });
        var agents = this.control.Services.GetRequiredService<ICodingAgents>();
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), "repo", "main"), this.token);
        string At(string name) => Path.Combine(worktree.Path, name);
        File.WriteAllText(At("login.py"), "not committed\n");
        File.WriteAllText(At("notes.txt"), "new\n");
        File.Delete(At("old.py"));

        (await agents.RunAsync(new CodingStep("claude", worktree, "do it", MayWrite: true), this.token)).ShouldBe("done");

        there.ShouldNotBe(worktree.Path);
        seen.ShouldBe(".gitignore|login.py|notes.txt|not committed");
        File.ReadAllText(At("login.py")).ShouldBe("changed there\n");
        File.ReadAllBytes(At("image.bin")).ShouldBe([0, 1, 255, 0]);
        File.Exists(At("notes.txt")).ShouldBeFalse();
        File.Exists(At("old.py")).ShouldBeFalse();
        Directory.Exists(At("bin")).ShouldBeFalse();

        // The next step finds the commit of the system and its own build; who only reads leaves nothing.
        (await agents.CheckpointAsync(worktree, "checkpoint", this.token)).ShouldContain("login.py");
        File.WriteAllText(At("login.py"), "again\n");
        (await agents.RunAsync(new CodingStep("claude", worktree, "look", MayWrite: false), this.token)).ShouldBe("done");
        seen.ShouldBe(".gitignore|image.bin|login.py|again");
        File.ReadAllText(Path.Combine(there!, "bin", "built")).ShouldBe("xx");
        File.ReadAllText(At("login.py")).ShouldBe("again\n");
        (await agents.RunAsync(new CodingStep("claude", worktree, "go on", MayWrite: true), this.token)).ShouldBe("done");
        seen.ShouldBe(".gitignore|image.bin|login.py|again");

        var runner = (await this.api.GetFromJsonAsync<List<RunnerDto>>("api/runners", this.token))!.ShouldHaveSingleItem();
        (runner.Name, runner.IsConnected, runner.Steps).ShouldBe(("one", true, 0));
        runner.Agents.ShouldBe(["claude"]);
    }

    [Fact]
    public async Task ARunnerThatGoes_CostsTheStep_AndNotTheRun()
    {
        var started = new TaskCompletionSource();
        await this.StartAsync("one", _ =>
        {
            started.TrySetResult();
            Thread.Sleep(1500);
            return "from the one that is gone";
        });
        var first = (await this.api.GetFromJsonAsync<List<RunnerDto>>("api/runners", this.token))!.Single();
        var agents = this.control.Services.GetRequiredService<ICodingAgents>();
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), "repo", "main"), this.token);
        var step = agents.RunAsync(new CodingStep("claude", worktree, "x", MayWrite: true), this.token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), this.token);
        await this.StartAsync("two", _ => "from the other");

        (await this.api.DeleteAsync($"api/runners/{first.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await step).ShouldBe("from the other");
    }

    [Fact]
    public async Task AStep_GoesWhereItsNeedsAreMet_OrWaitsForSuchARunner()
    {
        await this.StartAsync("plain", _ => "plain");
        await this.StartAsync("special", _ => "special", "gpu");
        var distributor = this.control.Services.GetRequiredService<Distributor>();
        var agents = this.control.Services.GetRequiredService<ICodingAgents>();
        var worktree = await agents.OpenWorktreeAsync(new RunRepository(Guid.NewGuid(), "repo", "main"), this.token);
        AgentRequest Needs(params string[] needs) => new(worktree.Path, Path.GetDirectoryName(Path.GetDirectoryName(worktree.GitDirectory))!, "claude", "x", true, true) { Needs = needs };

        (await distributor.RunAsync(Needs("GPU"), this.token)).Output.ShouldContain("special");

        var waiting = distributor.RunAsync(Needs("big"), this.token); // Issue #92.
        var work = distributor.Work.ShouldHaveSingleItem();
        (work.Runner, work.Waits).ShouldBe((null, "no connected runner has: big"));
        var board = (await this.api.GetFromJsonAsync<DashboardDto>("api/dashboard", this.token))!;
        board.Runners.Select(r => (r.Name, r.State)).ShouldBe([("plain", "Ready"), ("special", "Ready")]);
        board.Runners.Select(r => r.Since is null).ShouldBe([true, false], "only the special one has worked");

        await this.StartAsync("late", _ => "late", "big");
        (await waiting).Output.ShouldContain("late");
        distributor.Work.ShouldBeEmpty();
    }

    /// <summary>A stage in an office is reached by a runner that stands there (issue #55).</summary>
    [Fact]
    public async Task AStage_IsReachedByARunner_AndACommandThatWasLostIsNotRepeated()
    {
        AgentRequest? seen = null;
        var started = new TaskCompletionSource();
        await this.StartAsync("plain", _ => "wrong one");
        await this.StartAsync("there", request =>
        {
            seen = request;
            if (request.Text.Contains("slow"))
            {
                started.TrySetResult();
                Thread.Sleep(1500);
            }

            return "deployed";
        }, "office");
        var agents = this.control.Services.GetRequiredService<ICodingAgents>();
        var repository = new RunRepository(Guid.NewGuid(), "repo", "main");
        var worktree = await agents.OpenWorktreeAsync(repository, this.token);
        var stage = new ProjectStage { Name = "it's live", ReachedBy = StageReach.Runner, Target = "office", DeployCommand = "ship --key \"$STEP_SHOP_KEY\"" };
        var access = this.control.Services.GetRequiredService<IStageAccess>();
        Task<CommandResult> Deploy() => access.ChangeAsync(stage, new StageChange(StageAction.Deploy, "c1", null, repository, worktree), this.token);

        var result = await Deploy();
        (result.Passed, result.Output.Contains("deployed")).ShouldBe((true, true));
        seen!.Text.ShouldBe("export STAGE='it'\\''s live'; export COMMIT='c1'; export ACTION='deploy'; " + stage.DeployCommand);
        (seen.Harness, seen.MayWrite).ShouldBe((null, false));
        seen.Keys.ShouldBe(["STEP_SHOP_KEY"]);

        stage.DeployCommand = "slow";
        var lost = Deploy();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), this.token);
        var runner = (await this.api.GetFromJsonAsync<List<RunnerDto>>("api/runners", this.token))!.Single(r => r.Name == "there");
        await this.StartAsync("second", _ => "twice", "office");
        (await this.api.DeleteAsync($"api/runners/{runner.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Should.ThrowAsync<InvalidOperationException>(() => lost)).Message.ShouldContain("was lost");
    }

    [Theory]
    [InlineData("office", "make", HttpStatusCode.OK)]
    [InlineData("linux", "make", HttpStatusCode.BadRequest)]
    [InlineData("office, no good", "make", HttpStatusCode.BadRequest)]
    [InlineData("office", null, HttpStatusCode.BadRequest)]
    public async Task AStageOnARunner_NamesALabelAndACommand(string label, string? command, HttpStatusCode expected)
    {
        var project = (await (await this.api.PostAsJsonAsync("api/projects", new CreateProjectRequest("shop", string.Empty, null, null), this.token)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ProjectDetailDto>(this.token))!;
        var stage = new StageDto(Guid.Empty, "office", 1, "Test", "Runner", label, command, null, null, null, null, null, false, [], false);
        (await this.api.PostAsJsonAsync($"api/projects/{project.Id}/stages", stage, this.token)).StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task ACodeWorksOnce_AndWithoutAKeyThereIsNothing()
    {
        using var nobody = this.control.Server.CreateClient();
        (await nobody.PostAsJsonAsync("api/runners/codes", new { }, this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await nobody.PostAsJsonAsync("api/runner/poll", new RunnerHello(1, [], "1", [], []), this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await nobody.GetAsync($"api/runner/steps/{Guid.NewGuid()}/code", this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var code = await this.CodeAsync();
        var me = new RunnerRegistration(code, "one", "linux", "1", null);
        var registered = (await (await nobody.PostAsJsonAsync("api/runner/register", me, this.token)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<RunnerRegistered>(this.token))!;
        (await nobody.PostAsJsonAsync("api/runner/register", me, this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // The key opens what a runner needs and nothing else.
        nobody.DefaultRequestHeaders.Authorization = new("Bearer", registered.Key);
        (await nobody.GetAsync("api/projects", this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await nobody.GetAsync($"api/runner/steps/{Guid.NewGuid()}/code", this.token)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<string> CodeAsync() =>
        (await (await this.api.PostAsync("api/runners/codes", null, this.token)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<RunnerCodeDto>(this.token))!.Code;

    private async Task StartAsync(string name, Func<AgentRequest, string> agent, string labels = "")
    {
        var place = Path.Combine(this.root, "runner-" + name);
        var runner = new RunnerService(
            new RunnerOptions { Control = "http://localhost", Code = await this.CodeAsync(), Name = name, Labels = labels, StateDirectory = Path.Combine(place, "state") },
            new CodingAgentOptions { WorktreeRoot = Path.Combine(place, "trees"), Harnesses = { ["claude"] = new HarnessOptions() } },
            new FakeAgent(agent), new HttpClient(this.control.Server.CreateHandler()), NullLogger<RunnerService>.Instance);
        this.runners.Add(runner);
        await runner.StartAsync(CancellationToken.None);
        for (var i = 0; (await this.api.GetFromJsonAsync<List<RunnerDto>>("api/runners", this.token))!.All(r => r.Name != name || !r.IsConnected); i++)
        {
            i.ShouldBeLessThan(100, "the runner did not connect");
            await Task.Delay(50, this.token);
        }
    }

    private void Git(params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = this.Repo })!;
        git.WaitForExit();
        git.ExitCode.ShouldBe(0);
    }

    private sealed class FakeAgent(Func<AgentRequest, string> agent) : IAgentProcesses
    {
        public string? WhyUnavailable(string? harness, AgentConnection? connection = null) => null;

        public Task<string?> ProbeAsync(AgentConnection connection, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Dictionary<string, List<string>>> SignInsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new Dictionary<string, List<string>> { ["claude"] = ["subscription"] });

        public Task<ProcessResult> RunAsync(AgentRequest request, CancellationToken cancellationToken) =>
            Task.Run(() => new ProcessResult(0, $$"""{"type":"result","is_error":false,"result":"{{agent(request)}}"}""", string.Empty), cancellationToken);
    }
}
