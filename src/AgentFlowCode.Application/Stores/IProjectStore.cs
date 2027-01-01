namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

/// <summary>
/// Persistence port for projects with their repositories, backlogs and
/// backlog items (ADR 0011).
/// </summary>
public interface IProjectStore
{
    Task<IReadOnlyList<Project>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the project with repositories, backlogs and the backlog-repository links.</summary>
    Task<Project?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Project project, CancellationToken cancellationToken = default);

    Task UpdateBasicsAsync(Project project, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the project's task automation rules (ADR 0023). Returns false
    /// when the project does not exist.
    /// </summary>
    Task<bool> UpdateAutomationSettingsAsync(Guid projectId, ProjectAutomationSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Deletes the project; returns the outcome (not deleted when tasks still reference it).</summary>
    Task<ProjectDeleteResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<ProjectRepository?> GetRepositoryAsync(Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default);

    Task AddRepositoryAsync(ProjectRepository repository, CancellationToken cancellationToken = default);

    Task UpdateRepositoryAsync(ProjectRepository repository, CancellationToken cancellationToken = default);

    Task<bool> DeleteRepositoryAsync(Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default);

    Task<ProjectBacklog?> GetBacklogAsync(Guid projectId, Guid backlogId, CancellationToken cancellationToken = default);

    Task AddBacklogAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default);

    Task UpdateBacklogAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default);

    Task<bool> DeleteBacklogAsync(Guid projectId, Guid backlogId, CancellationToken cancellationToken = default);

    /// <summary>Replaces the set of repositories a backlog relates to; ids must belong to the backlog's project.</summary>
    Task<bool> SetBacklogRepositoriesAsync(Guid backlogId, IReadOnlyList<Guid> repositoryIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BacklogItem>> ListBacklogItemsAsync(Guid backlogId, CancellationToken cancellationToken = default);

    Task<BacklogItem?> GetBacklogItemAsync(Guid backlogItemId, CancellationToken cancellationToken = default);

    Task AddBacklogItemAsync(BacklogItem item, CancellationToken cancellationToken = default);

    Task<bool> DeleteBacklogItemAsync(Guid backlogItemId, CancellationToken cancellationToken = default);

    // ------------------------------------------------- backlog workflow wiring

    /// <summary>The workflow mappings of a backlog, newest first.</summary>
    Task<IReadOnlyList<BacklogWorkflowMapping>> ListWorkflowMappingsAsync(Guid backlogId, CancellationToken cancellationToken = default);

    /// <summary>Adds a type-to-workflow mapping; duplicates of the same type are rejected.</summary>
    Task<BacklogWorkflowMapping?> AddWorkflowMappingAsync(BacklogWorkflowMapping mapping, CancellationToken cancellationToken = default);

    Task<bool> DeleteWorkflowMappingAsync(Guid mappingId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets or clears the project's workflow assignment (ADR 0020): the id
    /// of a catalog workflow (global or project-owned custom) or null.
    /// Returns false when the project does not exist.
    /// </summary>
    Task<bool> SetWorkflowAssignmentAsync(Guid projectId, Guid? workflowId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The workflow a backlog item should run (ADR 0013 + ADR 0020): the
    /// item-type mapping first, then the project's workflow assignment
    /// (own custom workflow or assigned catalog workflow), then the backlog
    /// default. Null when none applies.
    /// </summary>
    Task<Guid?> ResolveWorkflowIdAsync(Guid backlogItemId, CancellationToken cancellationToken = default);
}

/// <summary>Outcome of a project delete attempt.</summary>
public enum ProjectDeleteResult
{
    Deleted,
    NotFound,
    ReferencedByTasks,
}
