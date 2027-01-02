namespace AgentFlowCode.Api.Contracts;

/// <summary>What does not go on without a person, of all projects (issue #122).</summary>
/// <param name="Runs">Runs that wait, the longest waiting first, then those that failed lately and were not tried again.</param>
/// <param name="Broken">What should answer and does not.</param>
public sealed record NeedsYouDto(IReadOnlyList<DashboardRunDto> Runs, IReadOnlyList<BrokenDto> Broken);

/// <param name="Kind">"stage", "connection" or "runner".</param>
/// <param name="Since">Since when it does not answer.</param>
public sealed record BrokenDto(string Kind, Guid Id, string Name, Guid? ProjectId, string? Project, DateTimeOffset? Since);
