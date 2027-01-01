namespace AgentFlowCode.UnitTests.Orchestration;

using AgentFlowCode.Application;
using AgentFlowCode.Application.Execution;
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
