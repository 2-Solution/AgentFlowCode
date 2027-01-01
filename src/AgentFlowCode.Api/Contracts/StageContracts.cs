namespace AgentFlowCode.Api.Contracts;

/// <summary>A stage of a project (ADR 0043), and what to save for one; the id is empty for a new one.</summary>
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
    Guid? ConnectionId = null);

public sealed record StageRecordDto(
    Guid StageId, Guid RunId, Guid TaskId, string TaskTitle, string Action, string Commit, bool Succeeded, string? Details, string? ApprovedBy, DateTimeOffset At);

/// <param name="Approvers">Everybody who can sign in, to choose from and to show names.</param>
public sealed record StagesResponse(IReadOnlyList<StageDto> Stages, IReadOnlyList<StageRecordDto> Records, IReadOnlyList<PersonDto> Approvers, bool MayChange);

public sealed record PersonDto(Guid Id, string Name);

/// <param name="Duty">Whose turn it is when something is wrong: Outage, or Access for a refused credential (ADR 0055).</param>
public sealed record StageStateDto(bool? IsHealthy, string? Version, string Details, string? Duty = null);
