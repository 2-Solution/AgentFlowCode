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
    private readonly bool proposesChoices;
    private readonly TimeSpan delay;

    /// <param name="id">Executor id, equal to the workflow node id.</param>
    /// <param name="role">Agent role (architect, implementer, ...).</param>
    /// <param name="harness">Agent harness identifier (currently: stub).</param>
    /// <param name="proposesChoices">True when the node's question takes the agent's own options (ADR 0029).</param>
    /// <param name="delay">How long the stub pretends to work; zero by default.</param>
    public StubAgentExecutor(string id, string role, string harness, bool proposesChoices = false, TimeSpan delay = default)
        : base(id)
    {
        this.role = role;
        this.harness = harness;
        this.proposesChoices = proposesChoices;
        this.delay = delay;
    }

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        if (this.delay > TimeSpan.Zero)
        {
            await Task.Delay(this.delay, cancellationToken);
        }

        var content = $"[{this.role}/{this.harness}] {this.role} handled '{message.Content}'.";

        if (!this.proposesChoices)
        {
            return new FlowMessage(NodeId, content);
        }

        // Same hand-over as a real agent: the options travel as a block in
        // the answer and are taken out again.
        var (text, proposal) = AgentQuestionProposal.Extract($"{content}\n\n{StubProposal.ToBlock()}");
        return new FlowMessage(NodeId, text) { Proposal = proposal };
    }

    private static readonly AgentQuestionProposal StubProposal = new(
        "How far should this requirement go?",
        [
            new("Smallest complete change", "Meets the requirement and nothing else; quick to review and easy to revert."),
            new("Include adjacent cleanup", "Also tidies the code the change touches; a larger diff to review."),
            new("Investigate first", "Reports findings and risks before any code is written."),
        ],
        "Smallest complete change");

    private string NodeId => this.Id;
}
