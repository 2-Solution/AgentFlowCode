namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Adapter for review loops: receives the answered choice from the question
/// router and turns it back into a <see cref="FlowMessage"/> that re-triggers
/// the loop target node (e.g. "revise" re-runs the implementer).
/// </summary>
/// <param name="id">Executor id (question node id + "#loopin").</param>
/// <param name="questionNodeId">Node whose question triggered the loop.</param>
/// <param name="targetId">Node to re-run.</param>
/// <param name="choice">The choice that activates this loop.</param>
/// <param name="onLoop">Called when the loop is taken.</param>
internal sealed class LoopInExecutor(string id, string questionNodeId, string targetId, string choice, Action? onLoop = null)
    : Executor<QuestionReply, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        QuestionReply message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        onLoop?.Invoke();
        var content = $"{message.Context}\n\nThe user sent this back to '{targetId}' ({choice}): {message.Answer}";
        return ValueTask.FromResult(new FlowMessage(questionNodeId, content) { IsFollowUp = true });
    }
}
