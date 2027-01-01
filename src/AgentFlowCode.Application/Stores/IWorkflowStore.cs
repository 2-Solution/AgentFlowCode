namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

/// <summary>
/// Persistence port for the workflow catalog (ADR 0011).
/// </summary>
public interface IWorkflowStore
{
    Task<IReadOnlyList<WorkflowDefinition>> ListAsync(CancellationToken cancellationToken = default);

    Task<WorkflowDefinition?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Adds the workflow and its first revision (ADR 0041).</summary>
    Task AddAsync(WorkflowDefinition workflow, string? changedBy = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the workflow and, when something changed, a new revision. The
    /// revision in <paramref name="workflow"/> is the one the change is based
    /// on; false when there is a newer one by now, and nothing is saved.
    /// </summary>
    Task<bool> UpdateAsync(
        WorkflowDefinition workflow, string? changedBy = null, int? restoredFrom = null, CancellationToken cancellationToken = default);

    /// <summary>Revisions of a workflow, newest first, without their YAML.</summary>
    Task<IReadOnlyList<WorkflowRevision>> ListRevisionsAsync(Guid workflowId, CancellationToken cancellationToken = default);

    Task<WorkflowRevision?> GetRevisionAsync(Guid workflowId, int number, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores which cards were moved (ADR 0032); null places all automatically.
    /// The definition and its change date stay untouched. False when the
    /// workflow does not exist.
    /// </summary>
    Task<bool> SetLayoutAsync(Guid id, string? layoutJson, CancellationToken cancellationToken = default);

    /// <summary>Deletes the workflow; returns the outcome (not deleted when still referenced by tasks).</summary>
    Task<WorkflowDeleteResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <summary>Outcome of a workflow delete attempt.</summary>
public enum WorkflowDeleteResult
{
    Deleted,
    NotFound,
    ReferencedByTasks,
}
