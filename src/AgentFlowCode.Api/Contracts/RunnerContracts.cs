namespace AgentFlowCode.Api.Contracts;

/// <param name="Labels">What steps may ask for; the system is always the first.</param>
/// <param name="Steps">How many it does right now.</param>
/// <param name="Agents">Coding agents that can work there.</param>
public sealed record RunnerDto(
    Guid Id, string Name, string System, string Version, IReadOnlyList<string> Labels, bool IsPaused, bool IsConnected, int Steps, int Slots,
    IReadOnlyList<string> Agents, DateTimeOffset CreatedAt, DateTimeOffset? LastSeenAt);

/// <param name="IsThere">False where only runners that registered do the work.</param>
public sealed record BuiltInRunnerDto(bool IsThere);

public sealed record SaveRunnerRequest(string Name, List<string>? Labels, bool IsPaused);

public sealed record RunnerCodeDto(string Code, DateTimeOffset ExpiresAt);
