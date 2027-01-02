namespace AgentFlowCode.Application.Backlogs;

using System.Collections.Concurrent;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Logging;

/// <summary>
/// The outcome of the automation for one backlog item (ADR 0023): the
/// persisted item, the task attached to it (if any) and a note for the
/// cases where no task was attached or not started.
/// </summary>
public sealed record BacklogItemAutomationOutcome(
    BacklogItem Item,
    Guid? TaskId,
    TaskItemState? TaskState,
    bool TaskCreatedNow,
    string? Note);

/// <summary>
/// Applies the project's task automation rules (ADR 0023) to the items a
/// backlog source returned: items are mirrored into the local store keyed
/// on (backlogId, externalId) — idempotent, a refetch never creates
/// duplicates — and every qualifying item gets exactly one task attached
/// ("dem Item wird intern ein Task angehängt").
///
/// The rules live on the project: <see cref="Project.AutoCreateTasks"/>
/// (default true — every issue becomes a task),
/// <see cref="Project.RequiredItemState"/> (the internal state an item must
/// have, mapped by <see cref="BacklogItemStateMapping"/>) and
/// <see cref="Project.StartMode"/> — Manual leaves the task in the created
/// state, Automatic starts processing immediately through the existing
/// orchestration start path.
///
/// The automation only reads from the source; <see cref="BacklogDesk"/> writes.
/// </summary>
public sealed class BacklogTaskAutomation(
    IProjectStore projectStore,
    BacklogMirror mirror,
    IRunPersistence persistence,
    IOrchestrationService orchestration,
    ILogger<BacklogTaskAutomation> logger)
{
    public async Task<IReadOnlyList<BacklogItemAutomationOutcome>> SyncAsync(
        Project project,
        ProjectBacklog backlog,
        BacklogItemsResult result,
        CancellationToken cancellationToken = default)
    {
        // Reading a backlog attaches tasks. Two people who open it at the same
        // moment must not both attach one, so a backlog is taken in turns.
        var turn = Turns.GetOrAdd(backlog.Id, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken);
        try
        {
            var items = await mirror.TakeAsync(backlog.Id, result, cancellationToken);
            var outcomes = new List<BacklogItemAutomationOutcome>(items.Count);
            foreach (var item in items)
            {
                outcomes.Add(await this.ProcessItemAsync(project, backlog, item, cancellationToken));
            }

            return outcomes;
        }
        finally
        {
            turn.Release();
        }
    }

    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Turns = [];

    private async Task<BacklogItemAutomationOutcome> ProcessItemAsync(
        Project project, ProjectBacklog backlog, BacklogItem item, CancellationToken cancellationToken)
    {
        var existingTask = await persistence.GetTaskForBacklogItemAsync(item.Id, cancellationToken);
        if (existingTask is not null)
        {
            // Idempotency: an item already having a task is skipped, a
            // refetch never creates a duplicate.
            return new BacklogItemAutomationOutcome(item, existingTask.Id, existingTask.State, false, null);
        }

        if (item.WorkedBy == BacklogWorker.Person)
        {
            return new BacklogItemAutomationOutcome(item, null, null, false, "done_by_a_person");
        }

        if (backlog.ProcessId is not null)
        {
            return new BacklogItemAutomationOutcome(item, null, null, false, "process"); // The process says when (ADR 0068).
        }

        if (!project.AutoCreateTasks)
        {
            return new BacklogItemAutomationOutcome(item, null, null, false, "auto_create_off");
        }

        if (item.State != project.RequiredItemState)
        {
            return new BacklogItemAutomationOutcome(item, null, null, false, "state_not_qualifying");
        }

        var workflowId = await projectStore.ResolveWorkflowIdAsync(item.Id, cancellationToken);
        if (workflowId is not { } catalogWorkflowId)
        {
            // ADR 0013: never guess a workflow; the item stays without a
            // task until the wiring exists (a later refetch attaches one).
            return new BacklogItemAutomationOutcome(item, null, null, false, "no_workflow_wired");
        }

        var task = NewTask(project.Id, item, catalogWorkflowId);
        await persistence.AddTaskAsync(task, cancellationToken);
        logger.LogInformation(
            "Attached task {TaskId} to backlog item {BacklogItemId} (project {ProjectId}, start mode {StartMode})",
            task.Id, item.Id, project.Id, project.StartMode);

        string? note = null;
        var taskState = task.State;
        if (project.StartMode == TaskStartMode.Automatic && item.Wave is null) // A wave starts its items itself (ADR 0046).
        {
            try
            {
                await orchestration.StartRunAsync(task.Id, cancellationToken);
                await persistence.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);
                taskState = TaskItemState.Started;
            }
            catch (Exception exception) when (
                exception is WorkflowInferenceException or InvalidOperationException
                && !cancellationToken.IsCancellationRequested)
            {
                // The task stays in the created state; the run did not start
                // until the workflow or its inference binding is fixed.
                note = "start_failed";
                logger.LogWarning(
                    exception, "Automatic start of task {TaskId} failed; the task stays in the created state", task.Id);
            }
        }

        return new BacklogItemAutomationOutcome(item, task.Id, taskState, true, note);
    }

    /// <summary>Persistence limit of <c>tasks.title</c>.</summary>
    internal const int MaxTaskTitleLength = 300;

    /// <summary>Persistence limit of <c>tasks.description</c>.</summary>
    internal const int MaxTaskDescriptionLength = 2000;

    internal static TaskItem NewTask(Guid projectId, BacklogItem item, Guid workflowId) => new()
    {
        Title = BacklogMirror.Truncate(item.Title, MaxTaskTitleLength)!,
        Description = BacklogMirror.Truncate(item.Description, MaxTaskDescriptionLength) ?? string.Empty,
        ProjectId = projectId,
        WorkflowId = workflowId,
        BacklogItemId = item.Id,
        State = TaskItemState.Created,
    };
}
