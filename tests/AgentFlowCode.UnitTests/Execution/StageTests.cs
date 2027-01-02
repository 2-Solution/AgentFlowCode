namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Stages;
using Microsoft.Agents.AI.Workflows;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>Stages and their rules (issue #42, ADR 0043).</summary>
public sealed class StageTests
{
    private const string Flow = """
        kind: Workflow
        id: w
        trigger: { kind: OnTaskCreated }
        actions:
          - { kind: System, id: d1, run: deploy, stage: staging }
          - { kind: System, id: v1, run: verifyStage, stage: staging, onFailure: back, maxLoops: 1, next: d2 }
          - { kind: System, id: back, run: rollback, stage: staging, next: end }
          - { kind: System, id: d2, run: deploy, stage: Production }
        """;

    private static readonly Guid Ada = Guid.NewGuid();

    private readonly ProjectStage staging = new() { Name = "staging", Order = 1, ReachedBy = StageReach.Ssh, Address = "https://s" };
    private readonly ProjectStage production = new() { Name = "production", Order = 2, Kind = StageKind.Production, ReachedBy = StageReach.Ssh, NeedsPreviousStage = true, NeedsApproval = true };
    private readonly List<StageRecord> records = [];
    private readonly IStageAccess access = Substitute.For<IStageAccess>();
    private readonly List<string> changes = [];
    private StageApproval? approval = new(Ada, "Ada");

    public StageTests()
    {
        this.access.ChangeAsync(default!, default!, default).ReturnsForAnyArgs(call =>
        {
            var change = call.Arg<StageChange>();
            this.changes.Add($"{change.Action} {call.Arg<ProjectStage>().Name} {change.Commit}");
            return new CommandResult(true, "done");
        });
        this.access.LookAsync(default!, default).ReturnsForAnyArgs(new StageStatus(true, "abcdef1", "answers with 200"));
    }

    [Fact]
    public async Task Commit_GoesThroughTheStages()
    {
        (await this.RunAsync()).ShouldBeNull();

        this.changes.ShouldBe(["Deploy staging abcdef123456", "Deploy production abcdef123456"]);
        this.records.Select(r => (r.Action, r.Succeeded)).ShouldBe([(StageAction.Deploy, true), (StageAction.Verify, true), (StageAction.Deploy, true)]);
        this.records[^1].ApprovedBy.ShouldBe("Ada");
    }

    [Fact]
    public async Task WrongVersion_BringsBackTheLastGoodCommit()
    {
        this.Was(this.staging, "0000000good", StageAction.Deploy, StageAction.Verify);
        this.access.LookAsync(default!, default).ReturnsForAnyArgs(new StageStatus(true, "0000000", "answers with 200"));

        (await this.RunAsync()).ShouldBeNull();

        this.changes.ShouldBe(["Deploy staging abcdef123456", "Rollback staging 0000000good"]);
        this.records.ShouldContain(r => r.Action == StageAction.Verify && !r.Succeeded && r.Details!.Contains("runs 0000000"));
    }

    [Fact]
    public async Task Production_IsRefused_WithoutApproval()
    {
        this.approval = null;

        (await this.RunAsync()).ShouldNotBeNull().ShouldContain("needs the approval of a person");

        this.changes.ShouldNotContain(c => c.Contains("production"));
    }

    [Fact]
    public async Task UnknownStage_IsNamed_WithThoseThereAre() =>
        (await this.RunAsync(Flow.Replace("stage: Production", "stage: live", StringComparison.Ordinal)))
            .ShouldNotBeNull().ShouldContain("no stage 'live'; it has: staging, production");

    [Fact]
    public void Rules_HoldWhateverTheWorkflowSays()
    {
        string? Why(StageAction action, StageApproval? by = null) =>
            StageRules.WhyNot(this.production, [this.staging, this.production], this.records, action, "c1", by);

        Why(StageAction.LoadTest, new(Ada, "Ada"))!.ShouldContain("never run there");
        Why(StageAction.EndToEndTest)!.ShouldContain("never run there");
        Why(StageAction.Deploy, new(Ada, "Ada"))!.ShouldContain("has not passed 'staging'");
        this.Was(this.staging, "c1", StageAction.Deploy);
        Why(StageAction.Deploy, new(Ada, "Ada"))!.ShouldContain("has not passed 'staging'"); // Deployed, but nobody looked.
        this.Was(this.staging, "c1", StageAction.Verify);
        Why(StageAction.Deploy, new(Ada, "Ada")).ShouldBeNull();

        this.production.ApproverIds = [Guid.NewGuid()];
        Why(StageAction.Deploy, new(Ada, "Ada"))!.ShouldContain("Ada may not approve");
        this.production.ApproverIds.Add(Ada);
        Why(StageAction.Deploy, new(Ada, "Ada")).ShouldBeNull();

        this.records.Add(new StageRecord { StageId = this.staging.Id, Commit = "c1", Action = StageAction.LoadTest, Succeeded = false, At = DateTimeOffset.UtcNow.AddMinutes(1) });
        Why(StageAction.Deploy, new(Ada, "Ada"))!.ShouldContain("has not passed 'staging'");
    }

    [Fact]
    public void Approval_EndsWithTheNextChange()
    {
        var dossier = new RunDossier("t", "d") { Approval = new(Ada, "Ada") };

        dossier.AddResult("review", "code-reviewer", "fine", "fine");
        dossier.Approval.ShouldNotBeNull();
        dossier.AddResult("code", "implementer", "changed", "changed");

        dossier.Approval.ShouldBeNull();
    }

    [Theory]
    [InlineData(400, 0.5, true)]
    [InlineData(501, 0.5, false)]
    [InlineData(400, 1.5, false)]
    public async Task LoadTest_IsDecidedByItsLimits(double p95, double errors, bool passes)
    {
        // Issue #41.
        this.access.LoadAsync(default!, default!, default).ReturnsForAnyArgs(new LoadReport(100, 10, 50, p95, 900, errors, new Dictionary<string, int>()));

        var error = await this.RunAsync(Flow[..Flow.IndexOf("  - { kind: System, id: v1", StringComparison.Ordinal)]
            + "  - { kind: System, id: l, run: loadTest, stage: staging, load: { path: /api, users: 5, seconds: 1, p95Ms: 500, errorPercent: 1 } }\n");

        (error is null).ShouldBe(passes, error);
        var record = this.records[^1];
        (record.Action, record.Succeeded).ShouldBe((StageAction.LoadTest, passes));
    }

    [Fact]
    public async Task LoadTest_OnProduction_IsRefused()
    {
        this.production.Address = "https://live";
        var error = await this.RunAsync(Flow[..Flow.IndexOf("  - { kind: System, id: d1", StringComparison.Ordinal)]
            + "  - { kind: System, id: l, run: loadTest, stage: production }\n");

        error.ShouldNotBeNull().ShouldContain("never run there");
        await this.access.DidNotReceiveWithAnyArgs().LoadAsync(default!, default!, default);
    }

    [Theory]
    [InlineData("""{"version":"1.0","commit":"abc1234"}""", "abc1234")]
    [InlineData(" abc1234\n", "abc1234")]
    [InlineData("<html>", null)]
    public void Version_IsReadFromTextOrJson(string answer, string? version) => StageAccess.ReadVersion(answer).ShouldBe(version);

    [Fact]
    public async Task Command_GetsItsStage_AndItsCredentialOnly()
    {
        Environment.SetEnvironmentVariable("AFC_TEST_STAGE_KEY", "top-secret-key");
        var directory = Directory.CreateTempSubdirectory("afc-stage-").FullName;
        try
        {
            var commands = new LocalStageCommands(new StageOptions());
            StageCommand Command(string text, string? credential) =>
                new(StageReach.Docker, "ssh://deploy@host", text, credential, directory, "sta'ging", "c1", "deploy");

            var result = await commands.RunAsync(
                Command($"echo \"$STAGE $COMMIT $ACTION $DOCKER_HOST ${{AFC_TEST_STAGE_KEY:-none}}\"; cat \"$HOME/key\"; {(OperatingSystem.IsWindows() ? "echo 600" : "stat -c %a \"$HOME/key\"")}", "AFC_TEST_STAGE_KEY"),
                TestContext.Current.CancellationToken);

            result.Output.ShouldBe("sta'ging c1 deploy ssh://deploy@host none\n***\n600\n");
            (await Should.ThrowAsync<InvalidOperationException>(() => commands.RunAsync(Command("true", "AFC_TEST_MISSING"), TestContext.Current.CancellationToken)))
                .Message.ShouldContain("AFC_TEST_MISSING");
            (await Should.ThrowAsync<InvalidOperationException>(() => commands.RunAsync(
                Command("true", null) with { ReachedBy = StageReach.Ssh, Target = "-oProxyCommand=evil" }, TestContext.Current.CancellationToken)))
                .Message.ShouldContain("not user@host");
        }
        finally
        {
            OwnFiles.DeleteFolder(directory);
        }
    }

    private void Was(ProjectStage stage, string commit, params StageAction[] actions) =>
        this.records.AddRange(actions.Select(a => new StageRecord { StageId = stage.Id, Commit = commit, Action = a, Succeeded = true }));

    private async Task<string?> RunAsync(string yaml = Flow)
    {
        var agents = Substitute.For<ICodingAgents>();
        agents.WhyUnavailable(default).ReturnsForAnyArgs((string?)null);
        agents.HeadAsync(default!, default).ReturnsForAnyArgs("abcdef123456");
        agents.OpenWorktreeAsync(default!, default).ReturnsForAnyArgs(new RunWorktree("/w", "b", "c0", "main"));
        var store = Substitute.For<IStageStore>();
        store.ListAsync(default, default).ReturnsForAnyArgs([this.staging, this.production]);
        store.ListRecordsAsync(default, default).ReturnsForAnyArgs(_ => [.. this.records.OrderByDescending(r => r.At)]);
        store.AddRecordAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            this.records.Add(call.Arg<StageRecord>());
            return Task.CompletedTask;
        });
        var factory = new MafWorkflowFactory(
            Substitute.For<IInferenceClientFactory>(), null, agents, Substitute.For<IPullRequests>(),
            new SystemStepOptions(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero) { HealthTimeout = TimeSpan.Zero }, new StageTools(store, this.access));
        var dossier = new RunDossier("Title", "Text")
        {
            Repository = new RunRepository(Guid.NewGuid(), "/r", "main"), ProjectId = Guid.NewGuid(), Approval = this.approval,
        };
        await using var run = await InProcessExecution.RunStreamingAsync(
            factory.Build(new WorkflowYamlParser().Parse(yaml), null, dossier), new FlowMessage("start", "Text"), cancellationToken: TestContext.Current.CancellationToken);
        string? error = null;
        await foreach (var e in run.WatchStreamAsync(TestContext.Current.CancellationToken))
        {
            error ??= (e as ExecutorFailedEvent)?.Data?.ToString();
        }

        return error;
    }
}
