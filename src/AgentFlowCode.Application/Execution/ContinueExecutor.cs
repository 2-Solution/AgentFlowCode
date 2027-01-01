namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Continues the flow after a question was answered with a non-loop choice:
/// receives the answered choice string from the question router and turns it
/// back into a <see cref="FlowMessage"/> for the next node of the chain (or,
/// at the end of a parallel branch, into the branch's join report).
/// </summary>
/// <param name="id">Executor id (question node id + "#next").</param>
/// <param name="questionNodeId">Node whose question was answered.</param>
internal sealed class ContinueExecutor(string id, string questionNodeId) : Executor<QuestionReply, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        QuestionReply message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var content = $"{message.Context}\n\nThe user answered '{questionNodeId}': {message.Answer}";
        return ValueTask.FromResult(new FlowMessage(questionNodeId, content) { Answer = message.Answer });
    }
}
