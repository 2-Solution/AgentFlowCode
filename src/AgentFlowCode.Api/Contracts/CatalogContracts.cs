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
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record WorkflowDetailDto(
    Guid Id,
    string Name,
    string Description,
    string Version,
    string Yaml,
    string? WorkflowId,
    string? Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    GraphDto Graph);

public sealed record SaveWorkflowRequest(
    string Name,
    string Description,
    string Version,
    string Yaml);

// ---------------------------------------------------------------------------
// Inference systems (registry)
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
    DateTimeOffset CreatedAt,
    IReadOnlyList<ProjectRepositoryDto> Repositories,
    IReadOnlyList<ProjectBacklogDto> Backlogs);

public sealed record ProjectRepositoryDto(
    Guid Id,
    string Name,
    string SourceType,
    string Location,
    string? DefaultBranch,
    string? TokenEnvVar);

public sealed record ProjectBacklogDto(
    Guid Id,
    string Name,
    string SourceType,
    string? BaseUrl,
    string? ProjectKey,
    string? TokenEnvVar,
    IReadOnlyList<Guid> RepositoryIds,
    Guid? DefaultWorkflowId = null);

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
    string? TokenEnvVar);

public sealed record SaveBacklogRequest(
    string Name,
    string SourceType,
    string? BaseUrl,
    string? ProjectKey,
    string? TokenEnvVar,
    IReadOnlyList<Guid>? RepositoryIds,
    Guid? DefaultWorkflowId = null);

public sealed record BacklogItemDto(
    Guid Id,
    string? ExternalId,
    string ItemTypeName,
    string Title,
    string? Description,
    DateTimeOffset CreatedAt);

public sealed record CreateBacklogItemRequest(string Title, string? Description, string? ItemTypeName = null);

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
        workflow.CreatedAt,
        workflow.UpdatedAt);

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

    public static ProjectRepositoryDto ToDto(Domain.ProjectRepository repository) => new(
        repository.Id,
        repository.Name,
        repository.SourceType.ToString(),
        repository.Location,
        repository.DefaultBranch,
        repository.TokenEnvVar);

    public static ProjectBacklogDto ToDto(Domain.ProjectBacklog backlog) => new(
        backlog.Id,
        backlog.Name,
        backlog.SourceType.ToString(),
        backlog.BaseUrl,
        backlog.ProjectKey,
        backlog.TokenEnvVar,
        backlog.Repositories.Select(r => r.Id).ToList(),
        backlog.DefaultWorkflowId);

    public static ProjectDetailDto ToDto(Domain.Project project) => new(
        project.Id,
        project.Name,
        project.Description,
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
        workflow.CreatedAt,
        workflow.UpdatedAt,
        graph is null
            ? new GraphDto(workflow.WorkflowId ?? "?", workflow.Title ?? workflow.Name, workflow.Description,
                "Unknown", [], [], string.Empty)
            : RunMapper.ToGraphDto(graph));

    public static BacklogItemDto ToDto(Domain.BacklogItem item) => new(
        item.Id,
        item.ExternalId,
        item.ItemTypeName,
        item.Title,
        item.Description,
        item.CreatedAt);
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
