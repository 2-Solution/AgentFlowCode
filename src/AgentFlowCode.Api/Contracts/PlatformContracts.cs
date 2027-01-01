namespace AgentFlowCode.Api.Contracts;

/// <param name="Problem">Why the agent cannot run on this server.</param>
/// <param name="SignedInBy">"subscription", "API key", or null.</param>
public sealed record AgentSignInDto(string Harness, string? Problem, string? SignedInBy);
