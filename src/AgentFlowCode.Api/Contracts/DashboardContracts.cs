namespace AgentFlowCode.Api.Contracts;

/// <summary>What matters now, of all projects or of one (issue #87).</summary>
/// <param name="NeedsYou">Runs that wait for a person or failed lately and were not tried again.</param>
/// <param name="Done">The ones finished last.</param>
/// <param name="Days">Ended runs of each of the last days, oldest first.</param>
public sealed record DashboardDto(
    IReadOnlyList<DashboardRunDto> NeedsYou, IReadOnlyList<DashboardRunDto> Running, IReadOnlyList<DashboardRunDto> Done,
    IReadOnlyList<DashboardDayDto> Days, IReadOnlyList<DashboardProjectDto> Projects);

public sealed record DashboardRunDto(Guid RunId, Guid TaskId, string Title, string? Project, TaskRunDto Run);

public sealed record DashboardDayDto(DateOnly Day, int Finished, int Failed);

/// <param name="Done">Tickets done, of all it has.</param>
public sealed record DashboardProjectDto(
    Guid Id, string Name, int ToDo, int InProgress, int Done, int Running, int NeedsYou, IReadOnlyList<DashboardStageDto> Stages);

/// <param name="IsWatched">It has an address that can be asked.</param>
/// <param name="Commit">What was released there last.</param>
public sealed record DashboardStageDto(Guid Id, string Name, bool IsWatched, string? Commit, string? Title, DateTimeOffset? At);
