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

    /// <summary>
    /// The task attached to a backlog item, if any (ADR 0023: one task per
    /// item — the idempotency anchor of the automation).
    /// </summary>
    Task<TaskItem?> GetTaskForBacklogItemAsync(Guid backlogItemId, CancellationToken cancellationToken = default);

    /// <summary>Persists the task's lifecycle state (ADR 0023).</summary>
    Task SetStartedByAsync(Guid taskId, string? startedBy, CancellationToken cancellationToken = default);

    Task SetBaseBranchAsync(Guid taskId, string? branch, CancellationToken cancellationToken = default);

    Task UpdateTaskStateAsync(Guid taskId, TaskItemState state, CancellationToken cancellationToken = default);

    Task<WorkflowRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>Returns the most recent run of a task, children included.</summary>
    Task<WorkflowRun?> GetLatestRunAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Where the latest run of each task stands; a task without a run is missing.</summary>
    Task<IReadOnlyDictionary<Guid, TaskProgress>> ListProgressAsync(CancellationToken cancellationToken = default);

    /// <summary>The runs of a project with their tasks, newest first.</summary>
    Task<IReadOnlyList<ProjectRun>> ListProjectRunsAsync(Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>The runs of a project that have not ended, with the workflow they follow and how far each step is.</summary>
    Task<IReadOnlyList<OpenRun>> ListOpenProjectRunsAsync(Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>Every run there was, newest first, or those of one project. Without what the runs did.</summary>
    Task<IReadOnlyList<RunListEntry>> ListRunsAsync(Guid? projectId, CancellationToken cancellationToken = default);

    /// <summary>The steps of these runs that work, wait or failed.</summary>
    Task<IReadOnlyDictionary<Guid, TaskProgress>> ListRunProgressAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken = default);

    /// <summary>Task and state of the latest run of each item that has a task.</summary>
    Task<IReadOnlyDictionary<Guid, (Guid TaskId, RunState? State)>> ListItemRunsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default);

    /// <summary>The workflow of the next run; earlier runs keep theirs.</summary>
    Task UpdateTaskWorkflowAsync(Guid taskId, Guid workflowId, CancellationToken cancellationToken = default);

    Task AddRunAsync(WorkflowRun run, CancellationToken cancellationToken = default);

    /// <summary>Persists changes of the run aggregate (state, node runs, questions, events).</summary>
    Task SaveRunAsync(WorkflowRun run, CancellationToken cancellationToken = default);

    /// <summary>Runs that have not ended, oldest first.</summary>
    Task<IReadOnlyList<Guid>> ListOpenRunsAsync(CancellationToken cancellationToken = default);

    /// <summary>Keeps a finished step of a run (ADR 0039).</summary>
    Task AddStepAsync(RunStep step, CancellationToken cancellationToken = default);

    /// <summary>The finished steps of a run in the order they ended.</summary>
    Task<IReadOnlyList<RunStep>> ListStepsAsync(Guid runId, CancellationToken cancellationToken = default);
}

/// <param name="Step">Titles of the steps that run, wait or failed.</param>
/// <param name="Since">Start of that step, or the end of the run.</param>
public sealed record TaskProgress(RunState State, string? Step, DateTimeOffset Since)
{
    public static TaskProgress Of(WorkflowRun run)
    {
        var failed = run.State == RunState.Failed;
        var steps = run.NodeRuns.Where(n => failed ? n.State == NodeRunState.Failed : n.State is not (NodeRunState.Pending or NodeRunState.Completed or NodeRunState.Failed)).ToList();
        if (steps.Count == 0)
        {
            steps = [.. run.NodeRuns.Where(n => n.NodeId == run.CurrentNodeId).TakeLast(1)];
        }

        return new TaskProgress(
            run.State,
            run.State == RunState.Completed || steps.Count == 0 ? null : string.Join(", ", steps.Select(n => n.Title).Distinct()),
            run.CompletedAt ?? steps.Max(n => n.StartedAt) ?? run.StartedAt);
    }
}

/// <summary>A run, without what it did.</summary>
public sealed record ProjectRun(Guid RunId, Guid TaskId, string Title, RunState State, DateTimeOffset StartedAt);

public sealed record OpenRun(Guid RunId, Guid TaskId, Guid WorkflowId, string Title, RunState State, string Yaml, IReadOnlyDictionary<string, NodeRunState> Steps);
