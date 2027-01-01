namespace AgentFlowCode.Application.Backlogs;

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
/// The automation only READS from the external source and creates local
/// tasks; nothing is ever written back to GitHub or Azure DevOps
/// (ADR 0016/0019).
/// </summary>
public sealed class BacklogTaskAutomation(
    IProjectStore projectStore,
    IBacklogItemStore itemStore,
    IRunPersistence persistence,
    IOrchestrationService orchestration,
    ILogger<BacklogTaskAutomation> logger)
{
    public async Task<IReadOnlyList<BacklogItemAutomationOutcome>> SyncAsync(
        Project project,
        ProjectBacklog backlog,
        IReadOnlyList<BacklogItem> fetchedItems,
        CancellationToken cancellationToken = default)
    {
        var outcomes = new List<BacklogItemAutomationOutcome>(fetchedItems.Count);
        foreach (var fetched in fetchedItems)
        {
            outcomes.Add(await this.ProcessItemAsync(project, backlog.Id, fetched, cancellationToken));
        }

        return outcomes;
    }

    private async Task<BacklogItemAutomationOutcome> ProcessItemAsync(
        Project project, Guid backlogId, BacklogItem fetched, CancellationToken cancellationToken)
    {
        var item = await this.MirrorItemAsync(backlogId, fetched, cancellationToken);

        var existingTask = await persistence.GetTaskForBacklogItemAsync(item.Id, cancellationToken);
        if (existingTask is not null)
        {
            // Idempotency: an item already having a task is skipped, a
            // refetch never creates a duplicate.
            return new BacklogItemAutomationOutcome(item, existingTask.Id, existingTask.State, false, null);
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

        var task = new TaskItem
        {
            Title = Truncate(item.Title, MaxTaskTitleLength),
            Description = Truncate(item.Description, MaxTaskDescriptionLength) ?? string.Empty,
            ProjectId = project.Id,
            WorkflowId = catalogWorkflowId,
            BacklogItemId = item.Id,
            State = TaskItemState.Created,
        };
        await persistence.AddTaskAsync(task, cancellationToken);
        logger.LogInformation(
            "Attached task {TaskId} to backlog item {BacklogItemId} (project {ProjectId}, start mode {StartMode})",
            task.Id, item.Id, project.Id, project.StartMode);

        string? note = null;
        var taskState = task.State;
        if (project.StartMode == TaskStartMode.Automatic)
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

    /// <summary>
    /// Persists the fetched item keyed on (backlogId, externalId): a first
    /// fetch inserts it, later fetches update title/description/type/state
    /// in place so the item id — and with it the task link — stays stable.
    /// Items without an external id (local items) are already persisted and
    /// returned unchanged.
    /// </summary>
    private async Task<BacklogItem> MirrorItemAsync(
        Guid backlogId, BacklogItem fetched, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fetched.ExternalId))
        {
            return fetched;
        }

        // Remote bodies are unlimited (GitHub issue bodies reach tens of
        // thousands of characters); the mirrored row and the attached task
        // have finite columns, so clamp both here — the single place where
        // remote content enters the local store.
        fetched.Title = Truncate(fetched.Title, MaxItemTitleLength)!;
        fetched.Description = Truncate(fetched.Description, MaxItemDescriptionLength);

        var existing = await itemStore.FindAsync(backlogId, fetched.ExternalId, cancellationToken);
        if (existing is null)
        {
            await itemStore.AddAsync(fetched, cancellationToken);
            return fetched;
        }

        existing.Title = fetched.Title;
        existing.Description = fetched.Description;
        existing.ItemTypeName = fetched.ItemTypeName;
        existing.State = fetched.State;
        await itemStore.UpdateAsync(existing, cancellationToken);
        return existing;
    }

    /// <summary>Persistence limit of <c>backlog_items.title</c>.</summary>
    internal const int MaxItemTitleLength = 300;

    /// <summary>Persistence limit of <c>backlog_items.description</c>.</summary>
    internal const int MaxItemDescriptionLength = 4000;

    /// <summary>Persistence limit of <c>tasks.title</c>.</summary>
    internal const int MaxTaskTitleLength = 300;

    /// <summary>Persistence limit of <c>tasks.description</c>.</summary>
    internal const int MaxTaskDescriptionLength = 2000;

    private static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
