namespace AgentFlowCode.Application.Execution;

/// <summary>
/// Message flowing between workflow executors. Carries the originating node
/// and the accumulated content.
/// </summary>
public sealed record FlowMessage(string NodeId, string Content);
