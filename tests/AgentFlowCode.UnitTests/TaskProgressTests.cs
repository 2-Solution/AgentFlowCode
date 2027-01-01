namespace AgentFlowCode.UnitTests;

using AgentFlowCode.Application;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>The state of a task in the lists.</summary>
public sealed class TaskProgressTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static WorkflowRun Run(RunState state, params (string Title, NodeRunState State)[] steps) => new()
    {
        State = state,
        StartedAt = Start,
        CurrentNodeId = "n0",
        CompletedAt = state is RunState.Completed or RunState.Failed ? Start.AddHours(1) : null,
        NodeRuns = [.. steps.Select((s, i) => new NodeRun { NodeId = $"n{i}", Title = s.Title, State = s.State, StartedAt = Start.AddMinutes(i) })],
    };

    [Fact]
    public void Running_NamesEveryStepThatRuns_AndSinceWhen() =>
        TaskProgress.Of(Run(RunState.Running, ("Plan", NodeRunState.Completed), ("Code Review", NodeRunState.Running), ("Security Review", NodeRunState.Running)))
            .ShouldBe(new TaskProgress(RunState.Running, "Code Review, Security Review", Start.AddMinutes(2)));

    [Fact]
    public void Failed_NamesTheStepThatFailed() =>
        TaskProgress.Of(Run(RunState.Failed, ("Plan", NodeRunState.Completed), ("Implement", NodeRunState.Failed))).ShouldBe(new TaskProgress(RunState.Failed, "Implement", Start.AddHours(1)));

    [Fact]
    public void Over_OrNotYetAtAStep_NamesNone()
    {
        TaskProgress.Of(Run(RunState.Completed, ("Plan", NodeRunState.Completed))).ShouldBe(new TaskProgress(RunState.Completed, null, Start.AddHours(1)));
        TaskProgress.Of(Run(RunState.Pending)).ShouldBe(new TaskProgress(RunState.Pending, null, Start));
    }
}
