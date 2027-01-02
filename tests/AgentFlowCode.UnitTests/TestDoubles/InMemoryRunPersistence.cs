namespace AgentFlowCode.UnitTests.TestDoubles;

using AgentFlowCode.Application;
using AgentFlowCode.Domain;

/// <summary>
/// In-memory <see cref="IRunPersistence"/> fake for unit tests. The stored
/// aggregates are kept by reference, mirroring the orchestrator's canonical
/// in-memory object.
/// </summary>
public sealed class InMemoryRunPersistence : IRunPersistence
{
    private readonly Dictionary<Guid, TaskItem> tasks = [];
    private readonly Dictionary<Guid, WorkflowRun> runs = [];

    public Task AddTaskAsync(TaskItem task, CancellationToken cancellationToken = default)
    {
        this.tasks[task.Id] = task;
        return Task.CompletedTask;
    }

    public Task<TaskItem?> GetTaskForBacklogItemAsync(Guid backlogItemId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.tasks.Values.FirstOrDefault(t => t.BacklogItemId == backlogItemId));

    public Task<IReadOnlyList<ProjectRun>> ListProjectRunsAsync(Guid projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<OpenRun>> ListOpenProjectRunsAsync(Guid projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<RunListEntry>> ListRunsAsync(Guid? projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<Guid, TaskProgress>> ListRunProgressAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<Guid, TaskProgress>> ListProgressAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task UpdateTaskWorkflowAsync(Guid taskId, Guid workflowId, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<IReadOnlyDictionary<Guid, (Guid TaskId, RunState? State)>> ListItemRunsAsync(
        IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task SetStartedByAsync(Guid taskId, string? startedBy, CancellationToken cancellationToken = default)
    {
        if (this.tasks.TryGetValue(taskId, out var task))
        {
            task.StartedBy = startedBy;
        }

        return Task.CompletedTask;
    }

    public Task SetBaseBranchAsync(Guid taskId, string? branch, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task UpdateTaskStateAsync(Guid taskId, TaskItemState state, CancellationToken cancellationToken = default)
    {
        if (this.tasks.TryGetValue(taskId, out var task))
        {
            task.State = state;
        }

        return Task.CompletedTask;
    }

    public Task<TaskItem?> GetTaskAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.tasks.GetValueOrDefault(taskId));

    public Task<IReadOnlyList<TaskItem>> ListTasksAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TaskItem>>([.. this.tasks.Values]);

    public Task AddRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        this.runs[run.Id] = run;
        return Task.CompletedTask;
    }

    public Task<WorkflowRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.runs.GetValueOrDefault(runId));

    public Task<WorkflowRun?> GetLatestRunAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.runs.Values
            .Where(r => r.TaskId == taskId)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefault());

    private readonly List<RunStep> steps = [];

    public Task<IReadOnlyList<Guid>> ListOpenRunsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. this.runs.Values.Where(r => r.State is not (RunState.Completed or RunState.Failed)).Select(r => r.Id)]);

    public Task AddStepAsync(RunStep step, CancellationToken cancellationToken = default)
    {
        lock (this.steps)
        {
            this.steps.Add(step);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RunStep>> ListStepsAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        lock (this.steps)
        {
            return Task.FromResult<IReadOnlyList<RunStep>>([.. this.steps.Where(s => s.RunId == runId)]);
        }
    }

    public Task SaveRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        if (!this.runs.TryGetValue(run.Id, out _))
        {
            this.runs[run.Id] = run;
        }

        return Task.CompletedTask;
    }
}
