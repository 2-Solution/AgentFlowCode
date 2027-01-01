namespace AgentFlowCode.Application.Execution;

/// <summary>
/// Settings of the stub agents (configuration section <c>StubAgents</c>), off
/// by default. <paramref name="Delay"/> (<c>DelaySeconds</c>) makes the
/// running states of a demo run visible; in the first
/// <paramref name="BlockingReviewRounds"/> rounds every stub review reports a
/// blocking finding, which shows the fix loop.
/// </summary>
public sealed record StubAgentOptions(TimeSpan Delay, int BlockingReviewRounds = 0);
