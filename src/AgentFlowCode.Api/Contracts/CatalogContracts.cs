namespace AgentFlowCode.Api.Contracts;

using AgentFlowCode.Application.WorkflowModeling;

// ---------------------------------------------------------------------------
// Workflows (catalog)
// ---------------------------------------------------------------------------

public sealed record WorkflowSummaryDto(
    Guid Id,
    string Name,
    string Description,
    string Version,
    string? WorkflowId,
    string? Title,
    Guid? ProjectId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsForBacklog = false);

public sealed record WorkflowDetailDto(
    Guid Id,
    string Name,
    string Description,
    string Version,
    string Yaml,
    string? WorkflowId,
    string? Title,
    Guid? ProjectId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    GraphDto Graph,
    /// <summary>Moved cards: node id to [columns, rows] away from the automatic position (ADR 0032).</summary>
    IReadOnlyDictionary<string, double[]>? Layout = null,
    int Revision = 0);

/// <summary>A state of a workflow (ADR 0041); the YAML only when a single one is asked for.</summary>
public sealed record WorkflowRevisionDto(
    int Number, string Name, string Description, string Version, string? ChangedBy, DateTimeOffset ChangedAt, int? RestoredFrom, string? Yaml)
{
    public static WorkflowRevisionDto Of(AgentFlowCode.Domain.WorkflowRevision r, bool withYaml) =>
        new(r.Number, r.Name, r.Description, r.Version, r.ChangedBy, r.ChangedAt, r.RestoredFrom, withYaml ? r.Yaml : null);
}

public sealed record SaveWorkflowRequest(
    string Name,
    string Description,
    string Version,
    string Yaml);

// ---------------------------------------------------------------------------
// Inference servers (registry)
// ---------------------------------------------------------------------------

public sealed record InferenceSystemDto(
    Guid Id,
    string Name,
    string Type,
    string BaseUrl,
    string DefaultModel,
    IReadOnlyList<string> Models,
    string? ApiKeyEnvVar,
    string? Notes,
    bool IsDefault);

public sealed record SaveInferenceSystemRequest(
    string Name,
    string Type,
    string BaseUrl,
    string DefaultModel,
    IReadOnlyList<string>? Models,
    string? ApiKeyEnvVar,
    string? Notes,
    bool IsDefault);

// ---------------------------------------------------------------------------
// Projects (repositories, backlogs, backlog items)
// ---------------------------------------------------------------------------

public sealed record ProjectSummaryDto(
    Guid Id,
    string Name,
    string Description,
    int RepositoryCount,
    int BacklogCount,
    DateTimeOffset CreatedAt);

public sealed record ProjectDetailDto(
    Guid Id,
    string Name,
    string Description,
    Guid? DefaultWorkflowId,
    bool AutoCreateTasks,
    string RequiredItemState,
    string StartMode,
    DateTimeOffset CreatedAt,
    IReadOnlyList<ProjectRepositoryDto> Repositories,
    IReadOnlyList<ProjectBacklogDto> Backlogs);

public sealed record ProjectRepositoryDto(
    Guid Id,
    string Name,
    string SourceType,
    string Location,
    string? DefaultBranch,
    string? TokenEnvVar,
    Guid? ConnectionId = null);

public sealed record ProjectBacklogDto(
    Guid Id,
    string Name,
    string SourceType,
    string? BaseUrl,
    string? ProjectKey,
    string? TokenEnvVar,
    IReadOnlyList<Guid> RepositoryIds,
    Guid? DefaultWorkflowId = null,
    bool WritesBack = false,
    Guid? ConnectionId = null,
    Guid? ProcessId = null);

public sealed record CreateProjectRequest(
    string Name,
    string Description,
    SaveRepositoryRequest? Repository,
    SaveBacklogRequest? Backlog);

public sealed record UpdateProjectRequest(string Name, string Description);

public sealed record SaveRepositoryRequest(
    string Name,
    string SourceType,
    string Location,
    string? DefaultBranch,
    string? TokenEnvVar,
    Guid? ConnectionId = null);

public sealed record SaveBacklogRequest(
    string Name,
    string SourceType,
    string? BaseUrl,
    string? ProjectKey,
    string? TokenEnvVar,
    IReadOnlyList<Guid>? RepositoryIds,
    Guid? DefaultWorkflowId = null,
    bool? WritesBack = null,
    Guid? ConnectionId = null,
    Guid? ProcessId = null);

public sealed record BacklogItemDto(
    Guid Id,
    string? ExternalId,
    string ItemTypeName,
    string Title,
    string? Description,
    DateTimeOffset CreatedAt,
    string State = "Open",
    Guid? TaskId = null,
    string? TaskState = null,
    int? Wave = null,
    string WorkedBy = "Agents",
    string? AssignedTo = null,
    Guid? WorkflowId = null,
    IReadOnlyList<Guid>? DependsOn = null,
    IReadOnlyList<string>? Labels = null,
    TaskRunDto? Run = null,
    Guid? ParentId = null,
    IReadOnlyList<Guid>? Related = null,
    string? Url = null,
    string? Phase = null,
    DateTimeOffset? PhaseSince = null,
    string? PhaseNote = null);

public sealed record CreateBacklogItemRequest(string Title, string? Description, string? ItemTypeName = null, Guid? ParentId = null);

/// <summary>What a person changes on an item of an own backlog.</summary>
public sealed record SaveBacklogItemRequest(string Title, string? Description, string? ItemTypeName, Guid? ParentId);

/// <summary>One backlog-item-type-to-workflow wiring of a backlog (ADR 0013).</summary>
public sealed record BacklogWorkflowMappingDto(
    Guid Id,
    Guid BacklogId,
    string ItemTypeName,
    Guid WorkflowId,
    string? WorkflowName,
    string? WorkflowTitle);

/// <summary>Create a backlog-item-type-to-workflow mapping.</summary>
public sealed record SaveBacklogWorkflowMappingRequest(string ItemTypeName, Guid WorkflowId);

/// <summary>The workflow a backlog item resolves to for task creation (ADR 0013).</summary>
public sealed record WorkflowResolutionDto(
    Guid? WorkflowCatalogId,
    string? WorkflowName,
    string? WorkflowTitle,
    string? Error);

/// <summary>Backlog items of a source that is not connected yet (stub connectors).</summary>
public sealed record BacklogItemsResponse(bool Connected, string State, IReadOnlyList<BacklogItemDto> Items);

/// <summary>
/// Operational state of an external connection (issue #7): the backlog
/// source state machine (ADR 0016) — "connected", "misconfigured",
/// "unreachable", "http_&lt;code&gt;" — plus "not_connected_yet" (stub
/// connectors) and "not_checked" (repository types without a connector).
/// </summary>
public sealed record ConnectionStateResponse(string State);

// ---------------------------------------------------------------------------
// Project workflow assignment and repo-derived workflow preview (ADR 0020)
// ---------------------------------------------------------------------------

/// <summary>One line of the derivation report: which file fed which proposed action.</summary>
public sealed record WorkflowDerivationReportEntryDto(
    string File,
    string Signal,
    string Strength,
    string? ProposedActionId,
    string? ProposedTitle,
    string? Note);

/// <summary>Repository-derived workflow preview: the draft spec, its graph and the report.</summary>
public sealed record WorkflowPreviewResponseDto(
    bool HasDraft,
    WorkflowSpec Draft,
    string? Yaml,
    GraphDto? Graph,
    IReadOnlyList<WorkflowDerivationReportEntryDto> Report,
    bool RefinedByLlm,
    string? RefinementNote);

/// <summary>Adopt a workflow YAML as the project's own custom workflow (ADR 0020).</summary>
public sealed record SaveProjectWorkflowRequest(string Name, string Yaml);

/// <summary>Result of adopting a custom workflow: the catalog entry and the updated project.</summary>
public sealed record AdoptWorkflowResponse(Guid WorkflowId, ProjectDetailDto Project);

/// <summary>Sets or clears the project's workflow assignment (Guid.Empty clears).</summary>
public sealed record SaveWorkflowAssignmentRequest(Guid WorkflowId);

/// <summary>Export a workflow as a backlog task that asks for maintaining it in the repository.</summary>
public sealed record ExportWorkflowTaskRequest(string Name, string Yaml);

// ---------------------------------------------------------------------------
// Project task automation (ADR 0023)
// ---------------------------------------------------------------------------

/// <summary>Sets the project's task automation rules (ADR 0023).</summary>
public sealed record SaveAutomationSettingsRequest(bool AutoCreateTasks, string RequiredItemState, string StartMode);

// ---------------------------------------------------------------------------
// Mapping
// ---------------------------------------------------------------------------

/// <summary>Maps the catalog aggregates to their API DTOs.</summary>
public static class CatalogMapper
{
    public static WorkflowSummaryDto ToSummaryDto(Domain.WorkflowDefinition workflow) => new(
        workflow.Id,
        workflow.Name,
        workflow.Description,
        workflow.Version,
        workflow.WorkflowId,
        workflow.Title,
        workflow.ProjectId,
        workflow.CreatedAt,
        workflow.UpdatedAt,
        Application.Backlogs.BacklogWork.IsForBacklog(workflow));

    public static InferenceSystemDto ToDto(Domain.InferenceSystem system) => new(
        system.Id,
        system.Name,
        system.Type,
        system.BaseUrl,
        system.DefaultModel,
        system.Models,
        system.ApiKeyEnvVar,
        system.Notes,
        system.IsDefault);

    public static ProjectSummaryDto ToSummaryDto(Domain.Project project) => new(
        project.Id,
        project.Name,
        project.Description,
        project.Repositories.Count,
        project.Backlogs.Count,
        project.CreatedAt);

    /// <summary>The name of a variable; a token stored with the connection has none.</summary>
    private static string? Named(string? reference) => Application.Credentials.IsStored(reference) ? null : reference;

    public static ProjectRepositoryDto ToDto(Domain.ProjectRepository repository) => new(
        repository.Id,
        repository.Name,
        repository.SourceType.ToString(),
        repository.Location,
        repository.DefaultBranch,
        Named(repository.TokenEnvVar),
        repository.ConnectionId);

    public static ProjectBacklogDto ToDto(Domain.ProjectBacklog backlog) => new(
        backlog.Id,
        backlog.Name,
        backlog.SourceType.ToString(),
        backlog.BaseUrl,
        backlog.ProjectKey,
        Named(backlog.TokenEnvVar),
        backlog.Repositories.Select(r => r.Id).ToList(),
        backlog.DefaultWorkflowId,
        backlog.WritesBack,
        backlog.ConnectionId,
        backlog.ProcessId);

    public static ProjectDetailDto ToDto(Domain.Project project) => new(
        project.Id,
        project.Name,
        project.Description,
        project.DefaultWorkflowId,
        project.AutoCreateTasks,
        project.RequiredItemState.ToString(),
        project.StartMode.ToString(),
        project.CreatedAt,
        project.Repositories.Select(ToDto).ToList(),
        project.Backlogs.Select(ToDto).ToList());

    public static WorkflowDetailDto ToDetailDto(
        Domain.WorkflowDefinition workflow, WorkflowGraph? graph) => new(
        workflow.Id,
        workflow.Name,
        workflow.Description,
        workflow.Version,
        workflow.Yaml,
        workflow.WorkflowId,
        workflow.Title,
        workflow.ProjectId,
        workflow.CreatedAt,
        workflow.UpdatedAt,
        graph is null
            ? new GraphDto(workflow.WorkflowId ?? "?", workflow.Title ?? workflow.Name, workflow.Description,
                "Unknown", [], [], string.Empty)
            : RunMapper.ToGraphDto(graph),
        workflow.LayoutJson is null
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double[]>>(workflow.LayoutJson),
        workflow.Revision);

    public static BacklogItemDto ToDto(Domain.BacklogItem item) => new(
        item.Id,
        item.ExternalId,
        item.ItemTypeName,
        item.Title,
        item.Description,
        item.CreatedAt,
        item.State.ToString(),
        Wave: item.Wave,
        WorkedBy: item.WorkedBy.ToString(),
        AssignedTo: item.AssignedTo,
        WorkflowId: item.WorkflowId,
        DependsOn: item.DependsOn,
        Labels: item.Labels,
        ParentId: item.ParentId,
        Phase: item.Phase, PhaseSince: item.PhaseSince, PhaseNote: item.PhaseNote);
}

/// <summary>Validate-YAML request (no persistence).</summary>
public sealed record ValidateWorkflowRequest(string Yaml);

/// <summary>Result of a workflow YAML validation: errors and, if valid, the graph model.</summary>
public sealed record WorkflowValidationDto(
    bool IsValid,
    IReadOnlyList<string> Errors,
    GraphDto? Graph,
    string? WorkflowId,
    string? Title);

/// <summary>Result of rendering a structured spec: the YAML plus the validation outcome.</summary>
public sealed record WorkflowRenderDto(
    string Yaml,
    bool IsValid,
    IReadOnlyList<string> Errors,
    GraphDto? Graph,
    string? WorkflowId = null,
    string? Title = null);
