namespace AgentFlowCode.Api.Contracts;

/// <summary>What matters now, of all projects or of one (issue #87).</summary>
/// <param name="NeedsYou">Runs that wait for a person or failed lately and were not tried again.</param>
/// <param name="Done">The ones finished last.</param>
/// <param name="Days">Ended runs of each of the last days, oldest first.</param>
public sealed record DashboardDto(
    IReadOnlyList<DashboardRunDto> NeedsYou, IReadOnlyList<DashboardRunDto> Running, IReadOnlyList<DashboardRunDto> Done,
    IReadOnlyList<DashboardDayDto> Days, IReadOnlyList<DashboardProjectDto> Projects)
{
    /// <summary>The built-in one first (issue #92).</summary>
    public IReadOnlyList<DashboardRunnerDto> Runners { get; init; } = [];

    /// <summary>Steps nobody does yet.</summary>
    public IReadOnlyList<DashboardWorkDto> Waiting { get; init; } = [];
}

/// <param name="Id">Null for the built-in one.</param>
/// <param name="State">"Ready", "Paused", "Gone", or "Off" for a built-in one that does no work.</param>
/// <param name="Since">Since when it is free, or was seen last; null when that is not known.</param>
/// <param name="Elsewhere">Steps of other projects, when one project is shown.</param>
/// <param name="IsMissed">It is not there, and a step waits that only needs what it has.</param>
public sealed record DashboardRunnerDto(
    Guid? Id, string Name, IReadOnlyList<string> Labels, string State, DateTimeOffset? Since, IReadOnlyList<DashboardWorkDto> Work, int Elsewhere, bool IsMissed);

/// <param name="Since">When the step began, or began to wait.</param>
/// <param name="Reason">Why it waits.</param>
public sealed record DashboardWorkDto(DashboardRunDto Run, string? Workflow, DateTimeOffset Since, string? Reason);

public sealed record DashboardRunDto(Guid RunId, Guid TaskId, string Title, string? Project, TaskRunDto Run);

public sealed record DashboardDayDto(DateOnly Day, int Finished, int Failed);

/// <param name="Done">Tickets done, of all it has.</param>
public sealed record DashboardProjectDto(
    Guid Id, string Name, int ToDo, int InProgress, int Done, int Running, int NeedsYou, IReadOnlyList<DashboardStageDto> Stages);

/// <param name="IsWatched">It has an address that can be asked.</param>
/// <param name="Commit">What was released there last.</param>
public sealed record DashboardStageDto(Guid Id, string Name, bool IsWatched, string? Commit, string? Title, DateTimeOffset? At);
