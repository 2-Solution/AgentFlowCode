namespace AgentFlowCode.Application.Execution;

/// <summary>
/// Message flowing between workflow executors. Carries the originating node
/// and the accumulated content.
/// </summary>
public sealed record FlowMessage(string NodeId, string Content)
{
    /// <summary>The option question the agent phrased itself, if any (ADR 0029).</summary>
    public AgentQuestionProposal? Proposal { get; init; }
}
