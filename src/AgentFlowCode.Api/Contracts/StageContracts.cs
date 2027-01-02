namespace AgentFlowCode.Api.Contracts;

/// <summary>A stage of a project (ADR 0043), and what to save for one; the id is empty for a new one.</summary>
/// <param name="Kind">Follows from the type; counts only while no type is given.</param>
/// <param name="Type">Name of its type, to show.</param>
/// <param name="DeviceId">The device it is on; then an address may be a path on it (ADR 0070).</param>
public sealed record StageDto(
    Guid Id,
    string Name,
    int Order,
    string Kind,
    string ReachedBy,
    string? Target,
    string? DeployCommand,
    string? RollbackCommand,
    string? CredentialEnvVar,
    string? Address,
    string? HealthAddress,
    string? VersionAddress,
    bool NeedsApproval,
    IReadOnlyList<Guid> ApproverIds,
    bool NeedsPreviousStage,
    Guid? ConnectionId = null,
    Guid? TypeId = null,
    string? Type = null,
    Guid? DeviceId = null);

public sealed record StageRecordDto(
    Guid StageId, Guid RunId, Guid TaskId, string TaskTitle, string Action, string Commit, bool Succeeded, string? Details, string? ApprovedBy, DateTimeOffset At);

/// <param name="Approvers">Everybody who can sign in, to choose from and to show names.</param>
public sealed record StagesResponse(IReadOnlyList<StageDto> Stages, IReadOnlyList<StageRecordDto> Records, IReadOnlyList<PersonDto> Approvers, bool MayChange,
    int Found = 0, IReadOnlyList<StageNowDto>? Now = null);

/// <summary>What is on a stage and what comes next (issue #81).</summary>
/// <param name="Current">The last deployment that succeeded.</param>
/// <param name="Passed">It was looked at after that and was in order.</param>
/// <param name="Coming">Runs with a deployment to it still before them.</param>
public sealed record StageNowDto(Guid StageId, StageRecordDto? Current, bool Passed, IReadOnlyList<ComingReleaseDto> Coming);

public sealed record ComingReleaseDto(Guid RunId, Guid TaskId, string Title, string State, bool IsDeploying);

/// <param name="From">A branch or a commit; empty takes the branch of the repository.</param>
public sealed record StartReleaseRequest(string? From = null);

public sealed record ReleaseStartedResponse(Guid TaskId);

public sealed record PersonDto(Guid Id, string Name);

/// <param name="Duty">Whose turn it is when something is wrong: Outage, or Access for a refused credential (ADR 0055).</param>
public sealed record StageStateDto(bool? IsHealthy, string? Version, string Details, string? Duty = null);

/// <summary>A stage type of all projects (ADR 0063); the id is empty for a new one.</summary>
public sealed record StageTypeDto(Guid Id, string Name, int Order, bool IsProduction);

/// <param name="Projects">All projects, also those without a stage.</param>
public sealed record StageTypesResponse(IReadOnlyList<StageTypeDto> Types, IReadOnlyList<PersonDto> Projects, IReadOnlyList<StageOfTypeDto> Stages, bool MayChange);

/// <param name="Commit">What was released there last.</param>
public sealed record StageOfTypeDto(Guid ProjectId, Guid StageId, Guid? TypeId, string Name, bool IsWatched, string? Commit);
