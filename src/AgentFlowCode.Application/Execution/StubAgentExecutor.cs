namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Deterministic stub "agent" for the first slice: no LLM or CLI call, it
/// produces a predictable output from the incoming message. Real harnesses
/// (e.g. a headless CLI agent) will replace this behind the same executor
/// contract in a later slice (see docs/adr/0008-agent-adapters.md).
/// </summary>
/// <param name="id">Executor id, equal to the workflow node id.</param>
/// <param name="role">Agent role (architect, implementer, ...).</param>
/// <param name="harness">Agent harness identifier (currently: stub).</param>
internal sealed class StubAgentExecutor(string id, string role, string harness)
    : Executor<FlowMessage, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var content = $"[{role}/{harness}] {role} handled '{message.Content}'.";

        return ValueTask.FromResult(new FlowMessage(id, content));
    }
}
