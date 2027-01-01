namespace AgentFlowCode.Application;

using AgentFlowCode.Domain;

/// <summary>
/// Persistence abstraction the orchestrator and the API use. Implemented with
/// EF Core in Infrastructure (SQLite/PostgreSQL).
/// </summary>
public interface IRunPersistence
{
    Task<TaskItem?> GetTaskAsync(Guid taskId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaskItem>> ListTasksAsync(CancellationToken cancellationToken = default);

    Task AddTaskAsync(TaskItem task, CancellationToken cancellationToken = default);

    Task<WorkflowRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>Returns the most recent run of a task, children included.</summary>
    Task<WorkflowRun?> GetLatestRunAsync(Guid taskId, CancellationToken cancellationToken = default);

    Task AddRunAsync(WorkflowRun run, CancellationToken cancellationToken = default);

    /// <summary>Persists changes of the run aggregate (state, node runs, questions, events).</summary>
    Task SaveRunAsync(WorkflowRun run, CancellationToken cancellationToken = default);
}
