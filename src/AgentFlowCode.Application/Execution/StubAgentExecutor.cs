namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Deterministic stub "agent" for the first slice: no LLM or CLI call, it
/// produces a predictable output from the incoming message. Real harnesses
/// (e.g. a headless CLI agent) will replace this behind the same executor
/// contract in a later slice (see docs/adr/0008-agent-adapters.md).
/// </summary>
internal sealed class StubAgentExecutor : Executor<FlowMessage, FlowMessage>
{
    private readonly string role;
    private readonly string harness;

    /// <param name="id">Executor id, equal to the workflow node id.</param>
    /// <param name="role">Agent role (architect, implementer, ...).</param>
    /// <param name="harness">Agent harness identifier (currently: stub).</param>
    public StubAgentExecutor(string id, string role, string harness)
        : base(id)
    {
        this.role = role;
        this.harness = harness;
    }

    public override ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var content = $"[{this.role}/{this.harness}] {this.role} handled '{message.Content}'.";

        return ValueTask.FromResult(new FlowMessage(NodeId, content));
    }

    private string NodeId => this.Id;
}
