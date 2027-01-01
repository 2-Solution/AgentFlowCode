namespace AgentFlowCode.UnitTests.Orchestration;

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Domain;
using AgentFlowCode.UnitTests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for run orchestration: question modes, state transitions and the
/// review loop, executed against the real MAF workflow engine with stub agents.
/// </summary>
public sealed class OrchestrationServiceTests
{
    private readonly InMemoryRunPersistence persistence = new();
    private readonly IRunEventBroadcaster broadcaster = Substitute.For<IRunEventBroadcaster>();
    private readonly OrchestrationService service;

    public OrchestrationServiceTests()
    {
        this.service = new OrchestrationService(
            new MafWorkflowFactory(new StubInferenceClientFactory()),
            new EmptyInferenceRegistry(),
            this.persistence,
            this.broadcaster,
            NullLogger<OrchestrationService>.Instance);
    }

    [Fact]
    public async Task StartRun_AutoMode_CompletesAllNodesWithoutInteraction()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewerAuto);

        await WaitForAsync(() => run.State == RunState.Completed);

        run.State.ShouldBe(RunState.Completed);
        run.NodeRuns.ShouldAllBe(n => n.State == NodeRunState.Completed);
        var question = run.Questions.Single();
        question.Answer.ShouldBe("approve");
        question.AutoAnswered.ShouldBeTrue();
        run.FinalOutput.ShouldNotBeNull();
    }

    [Fact]
    public async Task StartRun_AskMode_ParksRunInWaitingForUserUntilAnswered()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);

        run.State.ShouldBe(RunState.WaitingForUser);
        var question = run.Questions.Single();
        question.Answer.ShouldBeNull();
        question.Mode.ShouldBe(QuestionMode.Ask);
        run.NodeRuns.Single(n => n.NodeId == "code-reviewer").State.ShouldBe(NodeRunState.WaitingForUser);

        await this.service.AnswerQuestionAsync(run.Id, question.Id, "approve");

        await WaitForAsync(() => run.State == RunState.Completed);
        question.Answer.ShouldBe("approve");
        run.State.ShouldBe(RunState.Completed);
    }

    [Fact]
    public async Task AnswerQuestion_WithRevise_ReRunsImplementer()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var firstQuestion = run.Questions.Single();
        await this.service.AnswerQuestionAsync(run.Id, firstQuestion.Id, "revise");

        await WaitForAsync(() => run.State == RunState.WaitingForUser && run.Questions.Count == 2);

        var implementer = run.NodeRuns.Single(n => n.NodeId == "implementer");
        implementer.Iteration.ShouldBeGreaterThanOrEqualTo(1);

        var secondQuestion = run.Questions[1];
        await this.service.AnswerQuestionAsync(run.Id, secondQuestion.Id, "approve");

        await WaitForAsync(() => run.State == RunState.Completed);
        run.State.ShouldBe(RunState.Completed);
    }

    [Fact]
    public async Task StartRun_PauseMode_ParksRunUntilAnswered()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewerPause);

        await WaitForAsync(() => run.State == RunState.Paused);

        run.State.ShouldBe(RunState.Paused);
        run.Questions.Single().Mode.ShouldBe(QuestionMode.Pause);

        await this.service.AnswerQuestionAsync(run.Id, run.Questions.Single().Id, "approve");

        await WaitForAsync(() => run.State == RunState.Completed);
    }

    [Fact]
    public async Task AnswerQuestion_AfterMaxLoopsReached_AutoAnswersWithDefault()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        // Answer "revise" until the loop limit (3) is reached.
        await WaitForAsync(() => run.State is RunState.WaitingForUser or RunState.Paused);
        for (var i = 0; i < 3; i++)
        {
            var question = run.Questions.Last();
            await this.service.AnswerQuestionAsync(run.Id, question.Id, "revise");
            await WaitForAsync(() => run.Questions.Count > i + 1);
        }

        // After 3 answered revisions the next question is auto-answered.
        await WaitForAsync(() => run.State == RunState.Completed);
        var autoAnswered = run.Questions.Where(q => q.AutoAnswered).ToList();
        autoAnswered.ShouldNotBeEmpty();
        run.State.ShouldBe(RunState.Completed);
    }

    [Fact]
    public async Task AnswerQuestion_WithInvalidChoice_IsRejected()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();

        await Should.ThrowAsync<InvalidQuestionChoiceException>(
            () => this.service.AnswerQuestionAsync(run.Id, question.Id, "nonsense"));
    }

    // -------------------------------------------------------------- free text

    [Fact]
    public async Task AnswerQuestion_FreeText_FlowsIntoTheNextNode()
    {
        // ADR 0024: the answer of a free-text question becomes the input of
        // the next node, so the agent continues with the user's
        // understanding (real MAF engine, stub agents).
        const string yaml = """
            kind: Workflow
            id: understanding-first
            title: Understanding first
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: What is your understanding of the requirements?
                  mode: ask
              - kind: InvokeAgent
                id: implementer
                title: Implementer
                agent:
                  name: implementer
                  role: implementer
                  harness: stub
            """;

        var run = await this.StartRunAsync(yaml);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();
        question.ChoicesJson.ShouldBe("[]");
        run.NodeRuns.Single(n => n.NodeId == "architect").State.ShouldBe(NodeRunState.WaitingForUser);

        await this.service.AnswerQuestionAsync(run.Id, question.Id, "  Billing must stay reversible.  ");

        await WaitForAsync(() => run.State == RunState.Completed);
        question.Answer.ShouldBe("Billing must stay reversible.");
        run.NodeRuns.ShouldAllBe(n => n.State == NodeRunState.Completed);
        run.NodeRuns.Single(n => n.NodeId == "implementer")
            .Output.ShouldContain("Billing must stay reversible.");
        run.FinalOutput.ShouldNotBeNull();
    }

    [Fact]
    public async Task AnswerQuestion_FreeTextBlank_IsRejected()
    {
        var run = await this.StartRunAsync(FreeTextSample);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();

        await Should.ThrowAsync<InvalidQuestionAnswerException>(
            () => this.service.AnswerQuestionAsync(run.Id, question.Id, "   "));

        // The run stays parked; the question can still be answered.
        run.State.ShouldBe(RunState.WaitingForUser);
        await this.service.AnswerQuestionAsync(run.Id, question.Id, "Nothing open.");
        await WaitForAsync(() => run.Questions.Count == 2);
    }

    [Fact]
    public async Task AnswerQuestion_FreeTextOverTheCap_IsRejected()
    {
        var run = await this.StartRunAsync(FreeTextSample);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();

        await Should.ThrowAsync<InvalidQuestionAnswerException>(
            () => this.service.AnswerQuestionAsync(run.Id, question.Id, new string('x', InvalidQuestionAnswerException.MaxLength + 1)));
    }

    [Fact]
    public async Task StartRun_EmitsEventsAndBroadcastsThem()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewerAuto);

        await WaitForAsync(() => run.State == RunState.Completed);

        run.Events.Select(e => e.Type).ShouldContain(RunEventTypes.RunStarted);
        run.Events.Select(e => e.Type).ShouldContain(RunEventTypes.NodeStarted);
        run.Events.Select(e => e.Type).ShouldContain(RunEventTypes.NodeCompleted);
        run.Events.Select(e => e.Type).ShouldContain(RunEventTypes.QuestionRaised);
        run.Events.Select(e => e.Type).ShouldContain(RunEventTypes.RunCompleted);
        await this.broadcaster.Received().BroadcastAsync(
            Arg.Is<RunEvent>(e => e.Type == RunEventTypes.RunCompleted));
    }

    [Fact]
    public async Task StartRun_SelfLoop_AutoMode_Completes()
    {
        // Regression (issue #2): a question loop back to the same node (the
        // AgentFlow default workflow's "revise the plan" on the architect)
        // must be executable, not only loops to earlier nodes.
        const string yaml = """
            kind: Workflow
            id: self-loop
            title: Self loop
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: Plan ok?
                  choices: [approve, revise]
                  default: approve
                  mode: auto
                  loop:
                    choice: revise
                    target: architect
                    maxLoops: 2
              - kind: InvokeAgent
                id: implementer
                title: Implementer
                agent:
                  name: implementer
                  role: implementer
                  harness: stub
            """;

        var run = await this.StartRunAsync(yaml);

        await WaitForAsync(() => run.State == RunState.Completed);

        run.State.ShouldBe(RunState.Completed);
        run.NodeRuns.ShouldAllBe(n => n.State == NodeRunState.Completed);
        run.NodeRuns.Count(n => n.NodeId == "architect").ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task StartRun_AgentFlowDefaultSample_CompletesAllNodesWithForkAndJoin()
    {
        var run = await this.StartRunAsync(SampleWorkflows.AgentFlowDefault);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);

        // First question is the architect's understanding round: an option
        // question with a recommended choice and a free-text fallback
        // (ADR 0027); the answer flows into the approval node.
        var understanding = run.Questions.Single();
        understanding.ChoicesJson.ShouldContain("recommendation");
        understanding.RecommendedChoice.ShouldBe("recommendation");
        understanding.AllowFreeText.ShouldBeTrue();
        await this.service.AnswerQuestionAsync(run.Id, understanding.Id, "type-your-own");

        // Second question is the requirements approval (fixed choices).
        var approval = await WaitForQuestionAsync(run, "requirements-approval");
        approval.Prompt.ShouldContain("Approve");
        await this.service.AnswerQuestionAsync(run.Id, approval.Id, "approve");

        // Both review branches complete (fan-out + fan-in, ADR 0017) and the
        // join successor waits for the consolidate answer.
        await WaitForAsync(() => run.State == RunState.WaitingForUser && run.Questions.Count == 3);
        run.NodeRuns.Single(n => n.NodeId == "code-review").State.ShouldBe(NodeRunState.Completed);
        run.NodeRuns.Single(n => n.NodeId == "security-review").State.ShouldBe(NodeRunState.Completed);
        run.NodeRuns.Single(n => n.NodeId == "consolidate").State.ShouldBe(NodeRunState.WaitingForUser);

        // The consolidate question loops back to the implementer on "fix".
        var consolidateQuestion = run.Questions.Last();
        consolidateQuestion.Prompt.ShouldContain("Changes needed");
        await this.service.AnswerQuestionAsync(run.Id, consolidateQuestion.Id, "no-findings");

        await WaitForAsync(() => run.State == RunState.Completed);
        run.NodeRuns.Single(n => n.NodeId == "ready-for-pr").State.ShouldBe(NodeRunState.Completed);
        run.State.ShouldBe(RunState.Completed);
        run.FinalOutput.ShouldNotBeNull();
    }

    [Fact]
    public async Task StartRun_AgentFlowDefaultSample_LoopingFix_RerunsImplementerAndFork()
    {
        var run = await this.StartRunAsync(SampleWorkflows.AgentFlowDefault);

        // The architect's option question (ADR 0027); a declared choice
        // continues the run.
        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        await this.service.AnswerQuestionAsync(run.Id, run.Questions.Single().Id, "type-your-own");
        var approval = await WaitForQuestionAsync(run, "requirements-approval");
        await this.service.AnswerQuestionAsync(run.Id, approval.Id, "approve");

        var consolidate = await WaitForQuestionAsync(run, "consolidate");
        var firstImplementer = run.NodeRuns.Single(n => n.NodeId == "implementer").Iteration;
        var firstCodeReview = run.NodeRuns.Single(n => n.NodeId == "code-review").Iteration;

        // "fix" loops back to the implementer: implementer and both review
        // branches run again (loop back after the join, ADR 0017).
        await this.service.AnswerQuestionAsync(run.Id, consolidate.Id, "fix");

        await WaitForAsync(() => run.NodeRuns.Single(n => n.NodeId == "code-review").Iteration > firstCodeReview);
        run.NodeRuns.Single(n => n.NodeId == "implementer").Iteration.ShouldBe(firstImplementer + 1);
        run.NodeRuns.Single(n => n.NodeId == "security-review").Iteration.ShouldBeGreaterThanOrEqualTo(1);

        var secondConsolidate = run.Questions.Last(q => q.NodeId == "consolidate" && q.Answer is null);
        await this.service.AnswerQuestionAsync(run.Id, secondConsolidate.Id, "no-findings");

        await WaitForAsync(() => run.State == RunState.Completed);
        run.State.ShouldBe(RunState.Completed);
    }

    [Fact]
    public async Task StartRun_AgentFlowDefaultSample_ReviseLoopsBackToArchitectBeforeTheFork()
    {
        var run = await this.StartRunAsync(SampleWorkflows.AgentFlowDefault);

        // Answer the architect's option question with a declared choice
        // (the free-text fallback is covered by the dedicated tests).
        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        await this.service.AnswerQuestionAsync(run.Id, run.Questions.Single().Id, "type-your-own");
        var approval = await WaitForQuestionAsync(run, "requirements-approval");
        Console.WriteLine("ANSWER revise for " + approval.Id);
        await this.service.AnswerQuestionAsync(run.Id, approval.Id, "revise");

        var architectIteration = run.NodeRuns.Single(n => n.NodeId == "architect").Iteration;

        // A "revise" answer re-runs the architect, which raises its option
        // question again (ADR 0027). The run may already park at the approval
        // again (the loop allowance is spent after the sample's maxLoops: 2)
        // before the re-asked question arrives, and questions arrive
        // unordered after persistence (ADR 0024), so wait for the open
        // question of the node.
        var reasked = await WaitForQuestionAsync(run, "architect");
        Console.WriteLine("GOT reasked " + reasked.Id);
        run.NodeRuns.Single(n => n.NodeId == "architect").Iteration.ShouldBeGreaterThan(architectIteration);
        reasked.Prompt.ShouldContain("propose 2-4 concrete");
        reasked.RecommendedChoice.ShouldBe("recommendation");
        await this.service.AnswerQuestionAsync(run.Id, reasked.Id, "type-your-own");

        var secondApproval = await WaitForQuestionAsync(run, "requirements-approval");
        await this.service.AnswerQuestionAsync(run.Id, secondApproval.Id, "approve");

        var consolidate = await WaitForQuestionAsync(run, "consolidate");
        consolidate.Prompt.ShouldContain("Changes needed");
    }

    [Fact]
    public async Task StartRun_ParallelBranchAgents_RunConcurrently_AndTheJoinWaitsForBoth()
    {
        // Proof of real concurrency (ADR 0017): both branch agents call their
        // inference endpoint through a handler that only completes once two
        // requests are in flight at the same time. The gate is awaited
        // asynchronously, so a sequential engine would let the first call
        // time out and the run would fail.
        var gate = new ConcurrentGateHandler();
        var system = new InferenceSystem
        {
            Name = "test-system",
            Type = "openai-compatible",
            BaseUrl = "http://inference.local/v1",
            DefaultModel = "unit-model",
        };
        var service = new OrchestrationService(
            new MafWorkflowFactory(new FixedClientFactory(gate)),
            new FixedInferenceRegistry(system),
            this.persistence,
            this.broadcaster,
            NullLogger<OrchestrationService>.Instance);

        const string yaml = """
            kind: Workflow
            id: concurrent-fork
            title: Concurrent fork
            trigger:
              kind: OnTaskCreated
            inference:
              default: test-system
            actions:
              - kind: InvokeAgent
                id: impl
                title: Impl
                agent:
                  name: impl
                  role: implementer
                  harness: stub
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: branch-a
                      title: A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: openai-compatible
                  - - kind: InvokeAgent
                      id: branch-b
                      title: B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: openai-compatible
              - kind: InvokeAgent
                id: cons
                title: Cons
                agent:
                  name: cons
                  role: consolidate
                  harness: stub
            """;

        var run = await this.StartRunAsync(service, yaml);

        await WaitForAsync(() => run.State is RunState.Completed or RunState.Failed);

        run.State.ShouldBe(RunState.Completed);
        run.NodeRuns.Single(n => n.NodeId == "branch-a").State.ShouldBe(NodeRunState.Completed);
        run.NodeRuns.Single(n => n.NodeId == "branch-b").State.ShouldBe(NodeRunState.Completed);

        // The join waits: the successor starts only after both branches completed.
        var consolidate = run.NodeRuns.Single(n => n.NodeId == "cons");
        consolidate.StartedAt.ShouldNotBeNull();
        consolidate.StartedAt!.Value.ShouldBeGreaterThanOrEqualTo(
            run.NodeRuns.Single(n => n.NodeId == "branch-a").CompletedAt!.Value);
        consolidate.StartedAt.Value.ShouldBeGreaterThanOrEqualTo(
            run.NodeRuns.Single(n => n.NodeId == "branch-b").CompletedAt!.Value);
    }

    /// <summary>Free-text question sample (ADR 0024): no choices, typed answer.</summary>
    private const string FreeTextSample = """
        kind: Workflow
        id: free-text
        title: Free text
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
            question:
              prompt: What is your understanding of the requirements?
              mode: ask
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
        """;

    /// <summary>Option question with a recommendation and a typed fallback (ADR 0027).</summary>
    private const string OptionSample = """
        kind: Workflow
        id: options
        title: Options with a recommendation
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
            question:
              prompt: How should billing stay reversible?
              choices: [soft-delete, feature-flag, hard-delete]
              recommended: soft-delete
              freeText: true
              mode: ask
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
        """;

    /// <summary>Option question with a recommendation but no free-text fallback.</summary>
    private const string OptionSampleWithoutFallback = """
        kind: Workflow
        id: options-strict
        title: Options without fallback
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
            question:
              prompt: How should billing stay reversible?
              choices: [soft-delete, hard-delete]
              recommended: hard-delete
              mode: ask
        """;

    // ------------------------------------------------- options + recommendation (ADR 0027)

    [Fact]
    public async Task AnswerQuestion_OptionQuestionWithFreeTextFallback_AcceptsAChoiceAndTypedText()
    {
        var run = await this.StartRunAsync(OptionSample);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();

        // A typed answer that is not a choice: allowed as the fallback.
        await this.service.AnswerQuestionAsync(run.Id, question.Id, "  Keep the legacy model behind a flag.  ");

        await WaitForAsync(() => run.State == RunState.Completed);
        question.Answer.ShouldBe("Keep the legacy model behind a flag.");
        run.NodeRuns.Single(n => n.NodeId == "implementer")
            .Output.ShouldContain("Keep the legacy model behind a flag.");
    }

    [Fact]
    public async Task AnswerQuestion_OptionQuestion_RejectsAnUndeclaredAnswerWithoutFallback()
    {
        var run = await this.StartRunAsync(OptionSampleWithoutFallback);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();
        question.RecommendedChoice.ShouldBe("hard-delete");

        await Should.ThrowAsync<InvalidQuestionChoiceException>(
            () => this.service.AnswerQuestionAsync(run.Id, question.Id, "something else"));

        // The declared choices still work.
        await this.service.AnswerQuestionAsync(run.Id, question.Id, "SOFT-DELETE");
        await WaitForAsync(() => run.State == RunState.Completed);
        question.Answer.ShouldBe("soft-delete");
    }

    [Fact]
    public async Task AnswerQuestion_OptionQuestion_FreeTextBlankFallback_IsRejected()
    {
        var run = await this.StartRunAsync(OptionSample);

        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        var question = run.Questions.Single();

        await Should.ThrowAsync<InvalidQuestionAnswerException>(
            () => this.service.AnswerQuestionAsync(run.Id, question.Id, "   "));
        run.State.ShouldBe(RunState.WaitingForUser);
    }


    private async Task<WorkflowRun> StartRunAsync(OrchestrationService service, string yaml)
    {
        var task = new TaskItem
        {
            Title = "Test task",
            Description = "Unit test task",
            Workflow = new WorkflowDefinition { Yaml = yaml },
        };
        await this.persistence.AddTaskAsync(task);

        return await service.StartRunAsync(task.Id);
    }

    /// <summary>
    /// Http handler that only answers once two requests are in flight at the
    /// same time. The wait is asynchronous (the handler must yield back to
    /// the workflow engine for the second branch to start).
    /// </summary>
    private sealed class ConcurrentGateHandler : HttpMessageHandler
    {
        private int arrivals;
        private readonly TaskCompletionSource bothInFlight =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref this.arrivals) >= 2)
            {
                this.bothInFlight.TrySetResult();
            }

            if (!this.bothInFlight.Task.IsCompleted)
            {
                await this.bothInFlight.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            var content = new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""", Encoding.UTF8, "application/json");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }
    }

    /// <summary>Inference registry with a single registered system.</summary>
    private sealed class FixedInferenceRegistry(InferenceSystem system) : IInferenceSystemRegistry
    {
        public Task<IReadOnlyDictionary<string, InferenceSystem>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, InferenceSystem>>(new Dictionary<string, InferenceSystem>
            {
                [system.Name] = system,
            });

        public Task<InferenceSystem?> GetDefaultAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<InferenceSystem?>(system);
    }

    /// <summary>Client factory answering through the blocking handler.</summary>
    private sealed class FixedClientFactory(HttpMessageHandler handler) : IInferenceClientFactory
    {
        public HttpClient Create(InferenceSystem system) => new(handler) { BaseAddress = new Uri(system.BaseUrl) };
    }

    private async Task<WorkflowRun> StartRunAsync(string yaml)
    {
        var task = new TaskItem
        {
            Title = "Test task",
            Description = "Unit test task",
            Workflow = new WorkflowDefinition { Yaml = yaml },
        };
        await this.persistence.AddTaskAsync(task);

        return await this.service.StartRunAsync(task.Id);
    }

    /// <summary>
    /// Waits until the run holds an unanswered question of the node and
    /// returns it. Run questions arrive unordered after persistence
    /// (ADR 0024), so the open question of the node is the marker.
    /// </summary>
    private static async Task<AgentQuestion> WaitForQuestionAsync(WorkflowRun run, string nodeId, TimeSpan? timeout = null)
    {
        AgentQuestion? found = null;
        await WaitForAsync(() =>
        {
            found = run.Questions.FirstOrDefault(q => q.NodeId == nodeId && q.Answer is null);
            return found is not null;
        }, timeout);
        return found!;
    }

    private static async Task WaitForAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not met in time.");
            }

            await Task.Delay(25);
        }
    }
}
