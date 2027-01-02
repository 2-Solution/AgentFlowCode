namespace AgentFlowCode.Api.Contracts;

/// <summary>A process (ADR 0068).</summary>
/// <param name="ProjectId">The project it belongs to; null is for all.</param>
/// <param name="Revision">Goes back with a change, so that nobody overwrites another.</param>
/// <param name="UsedBy">Backlogs that go through it.</param>
public sealed record ProcessDto(Guid Id, string Title, Guid? ProjectId, string Yaml, int Revision, DateTimeOffset UpdatedAt, string? UpdatedBy, IReadOnlyList<ProcessUseDto> UsedBy);

public sealed record ProcessUseDto(Guid ProjectId, string Project, Guid BacklogId, string Backlog);

/// <param name="Takes">What stands behind the colon, or null.</param>
public sealed record ProcessRuleDto(string Key, string Title, string? Takes);

/// <param name="Templates">Files to begin with; the first is the usual one.</param>
public sealed record ProcessesResponse(IReadOnlyList<ProcessDto> Processes, IReadOnlyList<string> Templates, IReadOnlyList<ProcessRuleDto> Rules);

/// <param name="Revision">The revision the change began with; 0 for a new one.</param>
public sealed record SaveProcessRequest(string Yaml, Guid? ProjectId, int Revision);

/// <param name="To">Id of the state.</param>
public sealed record MoveItemRequest(string To);

/// <param name="Missing">What is not fulfilled yet; empty when the ticket can go.</param>
public sealed record PossibleMoveDto(string To, string Title, IReadOnlyList<string> Missing);

/// <summary>Work that comes again and again (ADR 0068).</summary>
/// <param name="Next">When the schedule is next, if it has one.</param>
public sealed record RecurringDto(
    Guid Id, string Title, string Description, Guid BacklogId, Guid WorkflowId, IReadOnlyList<Guid> RepositoryIds, string On, string? Cron, string? Zone,
    string? CheckStep, IReadOnlyDictionary<string, string> CheckWith, bool IsOn, DateTimeOffset? Next, string? UpdatedBy, IReadOnlyList<RecurringTurnDto> Turns);

public sealed record RecurringTurnDto(Guid RepositoryId, bool IsDue, DateTimeOffset At, string Note, Guid? ItemId);

public sealed record RecurringTemplateDto(string Title, string Description, string On, string? Cron, string CheckId, string CheckYaml);

/// <param name="Triggers">What can make it due.</param>
public sealed record RecurringResponse(IReadOnlyList<RecurringDto> Work, IReadOnlyList<RecurringTemplateDto> Templates, IReadOnlyList<string> Triggers);

/// <param name="RepositoryIds">Empty is every repository of the project.</param>
/// <param name="CheckStep">Id of a step type with the yes/no result "work"; the ones of the templates are added when needed.</param>
public sealed record SaveRecurringRequest(
    string Title, string Description, Guid BacklogId, Guid WorkflowId, IReadOnlyList<Guid>? RepositoryIds, string On, string? Cron, string? Zone,
    string? CheckStep, IReadOnlyDictionary<string, string>? CheckWith, bool IsOn = true);
