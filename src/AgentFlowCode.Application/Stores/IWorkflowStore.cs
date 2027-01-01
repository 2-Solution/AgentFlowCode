namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

/// <summary>
/// Persistence port for the workflow catalog (ADR 0011).
/// </summary>
public interface IWorkflowStore
{
    Task<IReadOnlyList<WorkflowDefinition>> ListAsync(CancellationToken cancellationToken = default);

    Task<WorkflowDefinition?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(WorkflowDefinition workflow, CancellationToken cancellationToken = default);

    Task UpdateAsync(WorkflowDefinition workflow, CancellationToken cancellationToken = default);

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
