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

    /// <summary>Issue #30: a restart at every question, and the run still ends the same way.</summary>
    [Fact]
    public async Task Restart_KeepsFinishedSteps_AndTheOpenQuestionCanBeAnswered()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.AgentFlowDefault);
        var answered = 0;
        while (run.State != RunState.Completed)
        {
            await WaitForAsync(() => run.State is RunState.WaitingForUser or RunState.Completed or RunState.Failed);
            run.State.ShouldNotBe(RunState.Failed, run.ErrorMessage);
            if (run.Questions.FirstOrDefault(q => q.Answer is null) is not { } question)
            {
                continue;
            }

            var steps = (await this.persistence.ListStepsAsync(run.Id)).Count;
            var iterations = run.NodeRuns.Select(n => (n.NodeId, n.State, n.Iteration)).ToList();
            var restarted = this.NewService();
            await restarted.ResumeOpenRunsAsync();

            // The first approval is sent back once, so a loop is played again, too.
            var choice = question.NodeId == "requirements-approval" && answered++ == 0 ? "Keep the old API" :
                System.Text.Json.JsonSerializer.Deserialize<string[]>(question.ChoicesJson)![0];
            await AnswerWhenReadyAsync(restarted, run.Id, question.Id, choice);

            (await this.persistence.ListStepsAsync(run.Id)).Take(steps).Count().ShouldBe(steps);
            iterations.Count(n => n.State == NodeRunState.WaitingForUser).ShouldBe(1);
            await WaitForAsync(() => run.State == RunState.Completed || run.Questions.Any(q => q.Answer is null));
        }

        var journal = await this.persistence.ListStepsAsync(run.Id);
        journal.Select(s => (s.NodeId, s.Number)).ShouldBeUnique();
        journal.Count(s => s.NodeId == "implementer").ShouldBe(1);
        run.Questions.Select(q => q.Id).ShouldBeUnique();
        run.NodeRuns.ShouldAllBe(n => n.State == NodeRunState.Completed);
        journal.Single(s => s.NodeId == "implementer").Briefing.ShouldContain("Keep the old API");
        answered.ShouldBe(2);
    }

    [Fact]
    public async Task Resume_OfARunWithoutJournal_IsRefusedWithAReason()
    {
        var run = await this.StartRunAsync(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);
        await WaitForAsync(() => run.State == RunState.WaitingForUser);
        run.WorkflowYaml = string.Empty;

        await this.NewService().ResumeOpenRunsAsync();

        run.State.ShouldBe(RunState.Failed);
        run.ErrorMessage.ShouldNotBeNull().ShouldContain("start a new one");
    }

    private OrchestrationService NewService() => new(
        new MafWorkflowFactory(new StubInferenceClientFactory()), new EmptyInferenceRegistry(), this.persistence, this.broadcaster,
        NullLogger<OrchestrationService>.Instance);

    /// <summary>The replay needs a moment to reach the question.</summary>
    private static async Task AnswerWhenReadyAsync(OrchestrationService service, Guid runId, Guid questionId, string answer)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                await service.AnswerQuestionAsync(runId, questionId, answer);
                return;
            }
            catch (InvalidOperationException) when (i < 100)
            {
                await Task.Delay(20);
            }
        }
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
        run.FinalOutput.ShouldNotContain("FlowMessage {"); // the text, not the record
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
        await WaitForAsync(() => run.State == RunState.Completed);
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
        // (ADR 0029); the answer flows into the approval node.
        var understanding = run.Questions.Single();
        understanding.ChoicesJson.ShouldContain("Investigate first");
        understanding.RecommendedChoice.ShouldBe("Smallest complete change");
        understanding.ChoiceDetailsJson.ShouldNotBeNull();
        understanding.AllowFreeText.ShouldBeTrue();
        await this.service.AnswerQuestionAsync(run.Id, understanding.Id, "Investigate first");

        // Second question is the requirements approval (fixed choices).
        var approval = await WaitForQuestionAsync(run, "requirements-approval");
        approval.Prompt.ShouldContain("Approve");
        await this.service.AnswerQuestionAsync(run.Id, approval.Id, "approve");

        // Both reviews pass, so the findings are consolidated without a
        // question (ADR 0031); only the end needs a person again.
        var confirm = await WaitForQuestionAsync(run, "ready-for-pr");
        confirm.ChoicesJson.ShouldBe("[\"approve\"]");
        foreach (var step in new[] { "code-review", "security-review", "consolidate", "final-architect" })
        {
            run.NodeRuns.Single(n => n.NodeId == step).State.ShouldBe(NodeRunState.Completed);
        }

        run.NodeRuns.Single(n => n.NodeId == "consolidate").Output.ShouldContain("no blocking findings");
        await this.service.AnswerQuestionAsync(run.Id, confirm.Id, "approve");

        await WaitForAsync(() => run.State == RunState.Completed);
        run.Questions.Select(q => q.NodeId).ShouldBe(["architect", "requirements-approval", "ready-for-pr"]);
        run.FinalOutput.ShouldBe("approve");
    }

    [Fact]
    public async Task AgentFlowDefault_TheArchitectGoesOnWithTheAnswer()
    {
        // ADR 0031: the answer returns to the agent that asked, within the
        // same step; the approval sees the finished work.
        var run = await this.StartRunAsync(SampleWorkflows.AgentFlowDefault);
        var question = await WaitForQuestionAsync(run, "architect");
        await this.service.AnswerQuestionAsync(run.Id, question.Id, "Investigate first");

        await WaitForQuestionAsync(run, "requirements-approval");
        var architect = run.NodeRuns.Single(n => n.NodeId == "architect");
        architect.State.ShouldBe(NodeRunState.Completed);
        architect.Iteration.ShouldBe(0);
        architect.Output.ShouldContain("Test task");
        architect.Output.ShouldContain("How far should this requirement go? -> Investigate first");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task AgentFlowDefault_BlockingFindings_LoopToTheImplementerByThemselves(int rounds)
    {
        var service = this.ServiceWithStubs(new StubAgentOptions(TimeSpan.Zero, rounds));
        var run = await this.StartRunAsync(service, SampleWorkflows.AgentFlowDefault);
        await ApproveThePlanAsync(service, run);

        await WaitForQuestionAsync(run, "ready-for-pr");
        run.Questions.ShouldNotContain(q => q.NodeId == "consolidate");
        run.NodeRuns.Single(n => n.NodeId == "implementer").Iteration.ShouldBe(rounds);
        run.NodeRuns.Single(n => n.NodeId == "code-review").Iteration.ShouldBe(rounds);
        run.NodeRuns.Single(n => n.NodeId == "consolidate").Output.ShouldContain($"Review round {rounds + 1}: no blocking findings");
    }

    [Fact]
    public async Task AgentFlowDefault_AfterFiveReviewRounds_APersonDecides()
    {
        var service = this.ServiceWithStubs(new StubAgentOptions(TimeSpan.Zero, 99));
        var run = await this.StartRunAsync(service, SampleWorkflows.AgentFlowDefault);
        await ApproveThePlanAsync(service, run);

        var decision = await WaitForQuestionAsync(run, "consolidate");
        run.NodeRuns.Single(n => n.NodeId == "code-review").Iteration.ShouldBe(4);
        decision.Prompt.ShouldContain("Review round 5: still 2 blocking findings");
        decision.Prompt.ShouldContain("Error path is not covered");

        // One more round, then the same question: nothing is taken silently.
        await service.AnswerQuestionAsync(run.Id, decision.Id, "fix");
        var again = await WaitForQuestionAsync(run, "consolidate");
        run.NodeRuns.Single(n => n.NodeId == "implementer").Iteration.ShouldBe(5);
        await service.AnswerQuestionAsync(run.Id, again.Id, "accept");
        await WaitForQuestionAsync(run, "ready-for-pr");
    }

    [Fact]
    public async Task AgentFlowDefault_SendingThePlanBack_NeedsFeedback_AndIsLimited()
    {
        var run = await this.StartRunAsync(SampleWorkflows.AgentFlowDefault);
        var question = await WaitForQuestionAsync(run, "architect");
        await this.service.AnswerQuestionAsync(run.Id, question.Id, "Investigate first");

        for (var round = 1; round <= 3; round++)
        {
            var gate = await WaitForQuestionAsync(run, "requirements-approval");
            gate.ChoicesJson.ShouldBe("[\"approve\"]");
            gate.AllowFreeText.ShouldBeTrue();
            await Should.ThrowAsync<InvalidQuestionAnswerException>(() => this.service.AnswerQuestionAsync(run.Id, gate.Id, "revise"));
            await this.service.AnswerQuestionAsync(run.Id, gate.Id, $"Cover refunds {round}");
            await WaitForAsync(() => run.NodeRuns.Single(n => n.NodeId == "architect").Iteration == round);
        }

        // The rounds are used up: only approving is left, and never by default.
        var last = await WaitForQuestionAsync(run, "requirements-approval");
        run.NodeRuns.Single(n => n.NodeId == "architect").Output.ShouldContain("Cover refunds 3");
        last.AllowFreeText.ShouldBeFalse();
        last.AutoAnswered.ShouldBeFalse();
        await Should.ThrowAsync<InvalidQuestionChoiceException>(() => this.service.AnswerQuestionAsync(run.Id, last.Id, "more"));
        await this.service.AnswerQuestionAsync(run.Id, last.Id, "approve");
        await WaitForQuestionAsync(run, "ready-for-pr");
    }

    [Fact]
    public async Task AgentQuestions_ClearRequirement_AsksNothing()
    {
        var (run, prompts) = await this.RunWithAnswersAsync("All clear, here is the plan.");

        await WaitForAsync(() => run.State == RunState.Completed);
        run.Questions.ShouldBeEmpty();
        prompts.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AgentQuestions_SeveralOpenPoints_AreAskedOneByOne_AndAnsweredTogether()
    {
        var blocks = new AgentQuestionProposal("Which store?", [new("Postgres", "Known."), new("SQLite", null)], "Postgres").ToBlock()
            + "\n\n" + new AgentQuestionProposal("Keep old data?", [new("Yes", null), new("No", null)], "Yes").ToBlock();
        var (run, prompts) = await this.RunWithAnswersAsync("Draft plan.\n\n" + blocks, "Final plan.");

        var first = await WaitForQuestionAsync(run, "architect");
        first.Prompt.ShouldBe("Which store?");
        await this.scripted!.AnswerQuestionAsync(run.Id, first.Id, "SQLite");
        var second = await WaitForQuestionAsync(run, "architect");
        second.Prompt.ShouldBe("Keep old data?");
        prompts.Count.ShouldBe(1); // the agent waits for every answer
        await this.scripted.AnswerQuestionAsync(run.Id, second.Id, "Yes");

        await WaitForAsync(() => run.State == RunState.Completed);
        prompts.Count.ShouldBe(2);
        foreach (var part in new[] { "Test task", "Draft plan.", "Which store? -> SQLite", "Keep old data? -> Yes" })
        {
            prompts.Last().ShouldContain(part);
        }

        run.NodeRuns.Single().Output.ShouldBe("Final plan.");
    }

    [Fact]
    public async Task AgentQuestions_UnreadableQuestion_AsksTheDeclaredOne()
    {
        var (run, _) = await this.RunWithAnswersAsync("```agent-question\nnot json\n```", "Done.");

        var question = await WaitForQuestionAsync(run, "architect");
        question.Prompt.ShouldBe("What is unclear?");
        await this.scripted!.AnswerQuestionAsync(run.Id, question.Id, "Nothing, go on");
        await WaitForAsync(() => run.State == RunState.Completed);
    }

    private OrchestrationService? scripted;

    /// <summary>Runs one asking agent that gives the scripted answers in turn; returns what it was sent.</summary>
    private async Task<(WorkflowRun Run, IReadOnlyCollection<string> Prompts)> RunWithAnswersAsync(params string[] answers)
    {
        const string yaml = """
            kind: Workflow
            id: asks
            title: Asks
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: inference
                question:
                  prompt: What is unclear?
                  agentChoices: true
                  mode: ask
            """;
        var handler = new ScriptedHandler(answers);
        var system = new InferenceSystem { Name = "s", Type = "openai-compatible", BaseUrl = "http://inference.local/v1", DefaultModel = "m" };
        this.scripted = new OrchestrationService(
            new MafWorkflowFactory(new FixedClientFactory(handler)), new FixedInferenceRegistry(system),
            this.persistence, this.broadcaster, NullLogger<OrchestrationService>.Instance);
        return (await this.StartRunAsync(this.scripted, yaml), handler.Prompts);
    }

    private sealed class ScriptedHandler(string[] answers) : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Prompts { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            this.Prompts.Enqueue(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            var json = System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = answers[this.Prompts.Count - 1] } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task RealAgents_GetTheTask_TheApprovedPlan_AndTheHandOvers()
    {
        // Issue #24 / ADR 0033: the run started with the title only and each
        // step saw nothing but the answer before it.
        var handler = new RoleHandler();
        var system = new InferenceSystem { Name = "s", Type = "openai-compatible", BaseUrl = "http://inference.local/v1", DefaultModel = "m" };
        var service = new OrchestrationService(
            new MafWorkflowFactory(new FixedClientFactory(handler)), new FixedInferenceRegistry(system),
            this.persistence, this.broadcaster, NullLogger<OrchestrationService>.Instance);
        var run = await this.StartRunAsync(service, SampleWorkflows.AgentFlowDefault.Replace("harness: stub", "harness: openai-compatible", StringComparison.Ordinal));

        await service.AnswerQuestionAsync(run.Id, (await WaitForQuestionAsync(run, "architect")).Id, "Per user");
        await service.AnswerQuestionAsync(run.Id, (await WaitForQuestionAsync(run, "requirements-approval")).Id, "Cover refunds too");
        await WaitUntilAsync(() => run.Questions.Count(q => q.NodeId == "requirements-approval") == 2);
        await service.AnswerQuestionAsync(run.Id, run.Questions.Last().Id, "approve");
        await WaitForQuestionAsync(run, "ready-for-pr");

        var calls = handler.Calls.ToList();
        calls.ShouldAllBe(c => c.Brief.Contains("Unit test task", StringComparison.Ordinal));
        calls.Skip(1).ShouldAllBe(c => c.Brief.Contains("Lock per what? -> Per user", StringComparison.Ordinal));

        var revision = calls.Last(c => c.Role == "Architect");
        revision.Brief.ShouldContain("Cover refunds too");
        revision.Brief.ShouldNotContain("# Approved plan");

        var fix = calls.Last(c => c.Role == "Implementer").Brief;
        calls.Count(c => c.Role == "Implementer").ShouldBe(2);
        fix.ShouldContain("# Approved plan\n\nPLAN 3");
        fix.ShouldContain("# Your own last result\n\nCODE 1");
        fix.ShouldContain("[blocking] Broken");
        fix.ShouldContain("steps in order");
        fix.ShouldNotContain("PLAN 2");

        var verification = calls.Last();
        verification.Role.ShouldBe("Architect and verify");
        verification.Brief.ShouldContain("# Latest result of implementer\n\nCODE 2");
        verification.Brief.ShouldNotContain("CODE 1");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        condition().ShouldBeTrue();
    }

    private sealed class RoleHandler : HttpMessageHandler
    {
        private int plans;
        private int codes;
        private int reviews;

        public System.Collections.Concurrent.ConcurrentQueue<(string Role, string Brief)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var messages = body.RootElement.GetProperty("messages");
            var system = messages[0].GetProperty("content").GetString()!;
            var role = new[] { "Architect and verify", "Architect", "Orchestrator", "Implementer", "Code Reviewer", "Security Reviewer" }
                .First(r => system.StartsWith($"You are the {r}", StringComparison.Ordinal));
            this.Calls.Enqueue((role, messages[1].GetProperty("content").GetString()!));
            var answer = role switch
            {
                "Architect" when Interlocked.Increment(ref this.plans) == 1 =>
                    "DRAFT\n```agent-question\n{\"question\":\"Lock per what?\",\"choices\":[{\"label\":\"Per user\"},{\"label\":\"Per address\"}]}\n```",
                "Architect" => $"PLAN {this.plans}",
                "Orchestrator" => "LONG TEXT\n```handoff\nResult: steps in order\n```",
                "Implementer" => $"CODE {Interlocked.Increment(ref this.codes)}",
                "Code Reviewer" when Interlocked.Increment(ref this.reviews) == 1 =>
                    "R\n```review-findings\n{\"findings\":[{\"title\":\"Broken\",\"blocking\":true}]}\n```",
                "Code Reviewer" or "Security Reviewer" => "R\n```review-findings\n{\"findings\":[]}\n```",
                _ => "VERIFIED",
            };
            var json = System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = answer } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private OrchestrationService ServiceWithStubs(StubAgentOptions options) => new(
        new MafWorkflowFactory(new StubInferenceClientFactory(), options), new EmptyInferenceRegistry(),
        this.persistence, this.broadcaster, NullLogger<OrchestrationService>.Instance);

    private static async Task ApproveThePlanAsync(OrchestrationService service, WorkflowRun run)
    {
        var question = await WaitForQuestionAsync(run, "architect");
        await service.AnswerQuestionAsync(run.Id, question.Id, "Investigate first");
        var gate = await WaitForQuestionAsync(run, "requirements-approval");
        await service.AnswerQuestionAsync(run.Id, gate.Id, "approve");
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

    /// <summary>Option question with a recommendation and a typed fallback (ADR 0029).</summary>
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

    // ------------------------------------------------- options + recommendation (ADR 0029)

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
