namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Gives an agent the answers to its own questions, together with its task
/// and what it had worked out, so the same step goes on (ADR 0031).
/// </summary>
/// <param name="id">Executor id (question node id + "#resume").</param>
/// <param name="questionNodeId">Node whose agent asked.</param>
internal sealed class ResumeExecutor(string id, string questionNodeId) : Executor<QuestionReply, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        QuestionReply message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var content = $"{message.Input}\n\nYour work so far:\n{message.Context}\n\nThe user answered your questions:\n{message.Answer}";
        return ValueTask.FromResult(new FlowMessage(questionNodeId, content.Trim())
        {
            IsFollowUp = true,
            MayAsk = !message.IsAutomatic,
        });
    }
}
