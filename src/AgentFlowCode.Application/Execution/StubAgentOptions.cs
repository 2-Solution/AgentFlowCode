namespace AgentFlowCode.Application.Execution;

/// <summary>
/// Settings of the stub agents (configuration <c>StubAgents:DelaySeconds</c>).
/// A delay makes the running states of a demo run visible; off by default.
/// </summary>
public sealed record StubAgentOptions(TimeSpan Delay);
