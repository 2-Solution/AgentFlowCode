namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Hands its message on unchanged: a step without an agent (an approval, the
/// terminal step) and the point where the ways out of a question meet.
/// </summary>
/// <param name="id">Executor id.</param>
internal sealed class PassExecutor(string id) : Executor<FlowMessage, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(message);
}
