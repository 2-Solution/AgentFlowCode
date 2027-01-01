namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;
using Microsoft.Agents.AI.Workflows;
using Shouldly;
using Xunit;

/// <summary>Steps the system does itself (issue #26, ADR 0035), against fakes of git and the code host.</summary>
public sealed class SystemStepTests
{
    private const string Flow = """
        kind: Workflow
        id: w
        trigger: { kind: OnTaskCreated }
        actions:
          - { kind: InvokeAgent, id: code, agent: { name: a, role: implementer, harness: claude } }
          - { kind: System, id: check, run: checks, commands: [make test], onFailure: code, maxLoops: 2 }
          - { kind: System, id: open, run: openPullRequest }
          - { kind: System, id: merge, run: mergePullRequest }
        """;

    private readonly Fake fake = new();

    [Fact]
    public async Task RunsWithoutAPerson_FromTheChangeToTheMerge()
    {
        (await this.RunAsync(Flow)).ShouldBeNull();

        this.fake.Log.ShouldBe(["agent", "checks c1", "open", "merge c1"]);
    }

    [Fact]
    public async Task FailedCheck_GoesBackWithItsOutput_UntilItPasses()
    {
        this.fake.FailChecks = 1;

        (await this.RunAsync(Flow)).ShouldBeNull();

        this.fake.Log.ShouldBe(["agent", "checks c1", "agent", "checks c2", "open", "merge c2"]);
        this.fake.LastPrompt.ShouldContain("2 tests failed");
    }

    [Fact]
    public async Task CheckThatKeepsFailing_EndsTheRun_WithoutAPullRequest()
    {
        this.fake.FailChecks = 99;

        (await this.RunAsync(Flow)).ShouldNotBeNull().ShouldContain("2 tests failed");

        this.fake.Log.Count(l => l == "agent").ShouldBe(3);
        this.fake.Log.ShouldNotContain("open");
    }

    [Fact]
    public async Task RedCheckOfTheHost_RefusesTheMerge()
    {
        this.fake.Host = CheckState.Failed;

        (await this.RunAsync(Flow)).ShouldNotBeNull().ShouldContain("Merge refused");

        this.fake.Log.ShouldNotContain(l => l.StartsWith("merge"));
    }

    [Fact]
    public async Task UncheckedCommit_IsNotMerged()
    {
        var unchecked_ = string.Join('\n', Flow.Split('\n').Where(l => !l.Contains("id: check")));

        (await this.RunAsync(unchecked_)).ShouldNotBeNull().ShouldContain("nothing checked");

        this.fake.Log.ShouldNotContain(l => l.StartsWith("merge"));
    }

    [Theory]
    [InlineData("run: checks, commands: [make test]", "run: checks", "need at least one")]
    [InlineData("onFailure: code", "onFailure: nowhere", "another step")]
    [InlineData("run: openPullRequest", "run: launch", "must be one of")]
    [InlineData("id: open, run: openPullRequest", "id: open, run: awaitChecks", "needs an earlier step")]
    [InlineData("run: openPullRequest", "run: deploy", "names the stage")]
    [InlineData("run: openPullRequest", "run: loadTest, stage: s, load: { users: 9999 }", "at most 200 users")]
    [InlineData("run: openPullRequest", "run: loadTest, stage: s, load: { path: '//evil.example' }", "at most 200 users")]
    [InlineData("run: openPullRequest", "run: endToEndTests, commands: [t]", "either 'stage', or 'start'")]
    [InlineData("run: openPullRequest", "run: endToEndTests, commands: [t], start: s, address: 'http://live.example'", "either 'stage', or 'start'")]
    [InlineData("run: openPullRequest", "run: openPullRequest, stage: test", "names the stage")]
    [InlineData("harness: claude", "harness: claude, tools: [write]", "must contain 'read'")]
    public void WrongSteps_AreReported(string from, string to, string expected) =>
        Should.Throw<WorkflowParseException>(() => new WorkflowYamlParser().Parse(Flow.Replace(from, to, StringComparison.Ordinal)))
            .Message.ShouldContain(expected);

    [Fact]
    public void Editor_KeepsSystemStepsAndTools()
    {
        var yaml = Flow.Replace("harness: claude", "harness: claude, tools: [read, write]", StringComparison.Ordinal);
        var spec = WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse(yaml));
        var again = new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(spec));

        again.Actions[0].Agent!.Tools.ShouldBe(["read", "write"]);
        again.Actions[1].System!.Commands.ShouldBe(["make test"]);
        again.Actions[1].System!.OnFailure.ShouldBe("code");
        again.Actions[1].System!.MaxLoops.ShouldBe(2);
        again.Actions.Skip(1).Select(a => a.System!.Operation).ShouldBe(["checks", "openPullRequest", "mergePullRequest"]);
        WorkflowGraphBuilder.Build(again).Edges.ShouldContain(e => e.IsLoop && e.From == "check" && e.To == "code");
    }

    [Theory]
    [InlineData("type", "bug", "open")]
    [InlineData("label", "URGENT", "open")]
    [InlineData("onlyFiles", "docs/**", "open")]
    [InlineData("files", "**/*.md", "open")]
    [InlineData("size", "12", "open")]
    [InlineData("size", "13", "checks c1")]
    [InlineData("type", "story", "checks c1")]
    public async Task Decision_PicksTheWayByFacts(string when, string value, string next)
    {
        // Issue #39: a small change goes past the checks.
        var flow = Flow.Replace("  - { kind: System, id: check,", $"  - {{ kind: Decision, id: kind, cases: [{{ when: {when}, is: '{value}', to: open }}] }}\n  - {{ kind: System, id: check,", StringComparison.Ordinal);

        await this.RunAsync(flow);

        this.fake.Log[1].ShouldBe(next);
    }

    [Fact]
    public async Task UsedUpRounds_LeadOn_InsteadOfEndingTheRun()
    {
        this.fake.FailChecks = 99;
        var flow = Flow.Replace("maxLoops: 2 }", "maxLoops: 2, onGiveUp: open }", StringComparison.Ordinal);

        (await this.RunAsync(flow)).ShouldNotBeNull().ShouldContain("nothing checked"); // The merge still has its own rule.

        this.fake.Log.ShouldContain("open");
    }

    [Fact]
    public async Task FailedAgent_LeadsToItsFailureStep_AndAResumedRunTakesTheSameWay()
    {
        this.fake.FailAgent = true;
        var flow = Flow.Replace("harness: claude } }", "harness: claude }, onFailure: end }", StringComparison.Ordinal);
        var steps = new List<Domain.RunStep>();

        (await this.RunAsync(flow, steps)).ShouldBeNull();
        this.fake.FailAgent = false;
        (await this.RunAsync(flow, steps)).ShouldBeNull();

        steps.ShouldHaveSingleItem().IsFailed.ShouldBeTrue();
        this.fake.Log.ShouldBe(["agent"]);
    }

    [Theory]
    [InlineData("onFailure: code", "onFailure: code, next: merge", "'open' is not reached")]
    [InlineData("run: openPullRequest", "run: openPullRequest, next: check", "later step")]
    [InlineData("run: openPullRequest", "run: openPullRequest, onGiveUp: merge", "onGiveUp belongs")]
    public void WrongConnections_AreReported(string from, string to, string expected) =>
        Should.Throw<WorkflowParseException>(() => new WorkflowYamlParser().Parse(Flow.Replace(from, to, StringComparison.Ordinal)))
            .Message.ShouldContain(expected);

    private async Task<string?> RunAsync(string yaml, List<Domain.RunStep>? steps = null)
    {
        var factory = new MafWorkflowFactory(
            new NoInference(), null, this.fake, this.fake, new SystemStepOptions(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(5)));
        var dossier = new RunDossier("Title", "Text") { Repository = new RunRepository(Guid.NewGuid(), "/r", "main"),
            Item = new RunItem("Bug", ["urgent"]),
            Journal = steps is null ? null : new RunJournal(Guid.NewGuid(), [.. steps], step =>
            {
                steps.Add(step);
                return Task.CompletedTask;
            }),
        };
        var workflow = factory.Build(new WorkflowYamlParser().Parse(yaml), null, dossier);
        await using var run = await InProcessExecution.RunStreamingAsync(
            workflow, new FlowMessage("start", "Text"), cancellationToken: TestContext.Current.CancellationToken);
        string? error = null;
        await foreach (var e in run.WatchStreamAsync(TestContext.Current.CancellationToken))
        {
            error ??= (e as ExecutorFailedEvent)?.Data?.ToString();
        }

        return error;
    }

    private sealed class NoInference : IInferenceClientFactory
    {
        public HttpClient Create(Domain.InferenceSystem system) => throw new NotSupportedException();
    }

    private sealed class Fake : ICodingAgents, IPullRequests
    {
        private int commits;

        public List<string> Log { get; } = [];

        public int FailChecks { get; set; }

        public bool FailAgent { get; set; }

        public CheckState Host { get; set; } = CheckState.None;

        public string LastPrompt { get; private set; } = string.Empty;

        public string? WhyUnavailable(string? harness) => null;

        public Task<RunWorktree> OpenWorktreeAsync(RunRepository repository, CancellationToken cancellationToken) =>
            Task.FromResult(new RunWorktree("/w", "agentflow/x", "c0", "main"));

        public Task<string> RunAsync(CodingStep step, CancellationToken cancellationToken)
        {
            this.Log.Add("agent");
            if (this.FailAgent)
            {
                throw new InvalidOperationException("no answer");
            }

            this.LastPrompt = step.Prompt;
            return Task.FromResult("done");
        }

        public Task<string> CheckpointAsync(RunWorktree worktree, string message, CancellationToken cancellationToken)
        {
            this.commits++;
            return Task.FromResult("a.py | 1 +");
        }

        public Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ChangedFile>>([new("docs/a.md", 12)]);

        public Task<string> ChangesAsync(RunWorktree worktree, CancellationToken cancellationToken) => Task.FromResult("a.py | 1 +");

        public Task<string> HeadAsync(RunWorktree worktree, CancellationToken cancellationToken) => Task.FromResult($"c{this.commits}");

        public Task<CommandResult> RunCommandsAsync(RunWorktree worktree, IReadOnlyList<string> commands, CancellationToken cancellationToken)
        {
            this.Log.Add($"checks c{this.commits}");
            return Task.FromResult(this.FailChecks-- > 0 ? new CommandResult(false, "2 tests failed") : new CommandResult(true, string.Empty));
        }

        public Task<PullRequest> OpenAsync(RunRepository repository, RunWorktree worktree, string title, string body, CancellationToken cancellationToken)
        {
            this.Log.Add("open");
            return Task.FromResult(new PullRequest("1", "https://host/1"));
        }

        public Task<CheckReport> ChecksAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            Task.FromResult(new CheckReport(this.Host, string.Empty));

        public Task MergeAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            this.Log.Add($"merge {commit}");
            return Task.CompletedTask;
        }
    }
}
