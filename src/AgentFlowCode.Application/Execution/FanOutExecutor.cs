namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Fork executor of a parallel block (ADR 0017): passes the incoming message
/// through and fans it out to every branch head through the workflow's
/// fan-out edge. Its id equals the parallel action's id, so the run state
/// tracks it like any other node.
/// </summary>
/// <param name="id">Executor id, equal to the parallel block's node id.</param>
internal sealed class FanOutExecutor(string id) : Executor<FlowMessage, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(message);
    }
}
