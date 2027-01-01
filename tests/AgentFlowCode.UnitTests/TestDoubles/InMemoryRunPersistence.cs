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

    public Task SaveRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        if (!this.runs.TryGetValue(run.Id, out _))
        {
            this.runs[run.Id] = run;
        }

        return Task.CompletedTask;
    }
}
