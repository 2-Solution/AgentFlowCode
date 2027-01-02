namespace AgentFlowCode.Api.Contracts;

using AgentFlowCode.Application.Backlogs;

/// <summary>The plan of a run over a backlog (ADR 0046).</summary>
public sealed record BacklogPlanDto(
    IReadOnlyList<PlanEntry> Entries, IReadOnlyList<string> Notes, string? ChangedBy, DateTimeOffset? AppliedAt, IReadOnlyList<WorkflowChoiceDto> Workflows);

public sealed record WorkflowChoiceDto(Guid Id, string Name);

public sealed record SavePlanRequest(IReadOnlyList<PlanEntry> Entries);

/// <summary>What a person decides for one item.</summary>
public sealed record PlanItemRequest(int? Wave, string WorkedBy, string? AssignedTo, Guid? WorkflowId);

public sealed record SetItemStateRequest(string State);

/// <summary>Starts a workflow over a backlog; no items means all open ones.</summary>
public sealed record StartBacklogRunRequest(Guid WorkflowId, IReadOnlyList<Guid>? ItemIds);

/// <summary>An item of a run over a backlog and how far it is.</summary>
public sealed record BacklogProgressDto(BacklogItemDto Item, string? RunState);

public sealed record BacklogChangeDto(
    DateTimeOffset At, string Item, string By, bool IsRun, string What, string? Before, string? After, string? Problem, Guid? ItemId = null);
