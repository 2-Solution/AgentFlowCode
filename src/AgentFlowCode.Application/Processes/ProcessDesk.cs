namespace AgentFlowCode.Application.Processes;

using System.Collections.Concurrent;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Logging;

/// <summary>A way a ticket can take now.</summary>
/// <param name="Missing">What is not fulfilled yet; empty when it can go.</param>
public sealed record PossibleMove(ProcessState To, IReadOnlyList<string> Missing);

/// <summary>
/// Leads tickets through their process (ADR 0068): starts the workflows of the
/// states, moves tickets on, and keeps the rules for people as well.
/// </summary>
public sealed class ProcessDesk(
    IProcessStore processes, IProjectStore projects, IWorkflowStore workflows, IBacklogItemStore items, BacklogDesk desk, IRunPersistence runs,
    IOrchestrationService orchestration, ProcessRules rules, ILogger<ProcessDesk> logger, TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> turns = new();

    private DateOnly Today => DateOnly.FromDateTime(this.time.GetUtcNow().UtcDateTime);

    public async Task<ProcessDefinition?> OfAsync(ProjectBacklog backlog, CancellationToken cancellationToken)
    {
        if (backlog.ProcessId is not { } id || await processes.GetAsync(id, cancellationToken) is not { } stored)
        {
            return null;
        }

        try
        {
            return ProcessDefinition.Parse(stored.Yaml);
        }
        catch (WorkflowParseException e)
        {
            logger.LogWarning("Process {ProcessId} cannot be read: {Problem}", id, e.Errors[0]);
            return null;
        }
    }

    /// <summary>Goes once through every backlog that has a process.</summary>
    public async Task LookAsync(CancellationToken cancellationToken)
    {
        foreach (var listed in await projects.ListAsync(cancellationToken))
        {
            foreach (var backlog in listed.Backlogs.Where(b => b.ProcessId is not null))
            {
                try
                {
                    await this.WorkAsync(listed.Id, backlog, cancellationToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning(e, "The process of backlog {BacklogId} could not go on", backlog.Id);
                }
            }
        }
    }

    /// <summary>Moves on what can move on, in the order of the backlog.</summary>
    public async Task WorkAsync(Guid projectId, ProjectBacklog backlog, CancellationToken cancellationToken)
    {
        if (await this.OfAsync(backlog, cancellationToken) is not { } process)
        {
            return;
        }

        await this.InTurnAsync(backlog.Id, async () =>
        {
            var all = await this.PlacedAsync(process, backlog.Id, cancellationToken);
            foreach (var item in all.OrderBy(i => i.Rank ?? int.MaxValue).ThenBy(i => i.CreatedAt).ToList())
            {
                // A ticket may pass states nobody works in; the process has no circles of such moves.
                for (var i = 0; i < ProcessDefinition.MaxStates && await this.StepAsync(process, projectId, backlog, all, item, cancellationToken); i++)
                {
                }
            }

            return true;
        }, cancellationToken);
    }

    /// <summary>A person moves a ticket.</summary>
    /// <returns>What stands against it; empty when it is moved.</returns>
    public async Task<IReadOnlyList<string>> MoveAsync(Guid projectId, ProjectBacklog backlog, Guid itemId, string to, string person, CancellationToken cancellationToken)
    {
        if (await this.OfAsync(backlog, cancellationToken) is not { } process)
        {
            return ["This backlog has no process."];
        }

        return await this.InTurnAsync<IReadOnlyList<string>>(backlog.Id, async () =>
        {
            var all = await this.PlacedAsync(process, backlog.Id, cancellationToken);
            if (all.FirstOrDefault(i => i.Id == itemId) is not { } item || process.Find(to) is not { } target)
            {
                return ["This ticket or state does not exist."];
            }

            if (item.Phase == to)
            {
                return [];
            }

            if (process.Ways(item.Phase!).FirstOrDefault(m => m.To == to) is not { } move)
            {
                return [$"From '{process.Find(item.Phase)!.Title}' there is no way to '{target.Title}'."];
            }

            var (_, run, last) = await this.RunOfAsync(item, cancellationToken);
            if (run is not null && run.State is not (RunState.Completed or RunState.Failed))
            {
                return ["A workflow is working on it."];
            }

            var missing = await this.MissingAsync(process, move, all, item, last, person, cancellationToken);
            if (missing.Count == 0)
            {
                await this.PutAsync(backlog, item, process, target, new BacklogActor(null, person, null, []), cancellationToken);
                await this.StepAsync(process, projectId, backlog, all, item, cancellationToken);
            }

            return missing;
        }, cancellationToken);
    }

    /// <summary>Where a ticket can go from here, for a person.</summary>
    public async Task<IReadOnlyList<PossibleMove>> PossibleAsync(ProcessDefinition process, IReadOnlyList<BacklogItem> all, BacklogItem item, string person, CancellationToken cancellationToken)
    {
        var (_, _, last) = await this.RunOfAsync(item, cancellationToken);
        var found = new List<PossibleMove>();
        foreach (var move in process.Ways(PhaseOf(process, item).Id))
        {
            found.Add(new PossibleMove(process.Find(move.To)!, await this.MissingAsync(process, move, all, item, last, person, cancellationToken)));
        }

        return found;
    }

    /// <summary>The state a ticket is in; one the process does not know any more counts as its first that fits.</summary>
    public static ProcessState PhaseOf(ProcessDefinition process, BacklogItem item) =>
        process.Find(item.Phase) is { } phase && (item.PhaseSeen is null || item.PhaseSeen == item.State || phase.Is == item.State) ? phase : process.FirstFor(item.State);

    private async Task<T> InTurnAsync<T>(Guid backlog, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        var turn = this.turns.GetOrAdd(backlog, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken);
        try
        {
            return await work();
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>All tickets, each in a state of the process: new ones, and those somebody moved in the tracker.</summary>
    private async Task<List<BacklogItem>> PlacedAsync(ProcessDefinition process, Guid backlogId, CancellationToken cancellationToken)
    {
        var all = (await items.ListAsync(backlogId, cancellationToken)).ToList();
        foreach (var item in all)
        {
            var phase = PhaseOf(process, item);
            if (item.Phase == phase.Id && item.PhaseSeen == item.State)
            {
                continue;
            }

            if (item.Phase != phase.Id)
            {
                (item.Phase, item.PhaseSince, item.PhaseNote) = (phase.Id, this.time.GetUtcNow(), null);
            }

            item.PhaseSeen = item.State;
            await items.SavePhaseAsync(item, [], cancellationToken);
        }

        return all;
    }

    /// <summary>The next thing that happens with a ticket by itself.</summary>
    /// <returns>Whether it moved.</returns>
    private async Task<bool> StepAsync(
        ProcessDefinition process, Guid projectId, ProjectBacklog backlog, IReadOnlyList<BacklogItem> all, BacklogItem item, CancellationToken cancellationToken)
    {
        var state = process.Find(item.Phase)!;
        var (task, run, last) = await this.RunOfAsync(item, cancellationToken);
        var system = new BacklogActor(StepCatalog.UpdateTicket, "process", run?.Id, [item.Id]);
        if (state.By == ProcessWorker.Workflow && item.WorkedBy == BacklogWorker.Agents)
        {
            if (run is null)
            {
                await this.NoteAsync(item, await this.StartAsync(projectId, state, item, task, cancellationToken), cancellationToken);
                return false;
            }

            if (run.State is not (RunState.Completed or RunState.Failed))
            {
                return false;
            }

            if ((run.State == RunState.Completed ? state.Then : state.Otherwise) is not { } next)
            {
                await this.NoteAsync(item, "The workflow failed.", cancellationToken);
                return false;
            }

            var way = process.From(state.Id).FirstOrDefault(m => m.To == next) ?? new ProcessMove(state.Id, next, [], true);
            if (run.State == RunState.Failed)
            {
                way = way with { Rules = [] }; // The way back after a failure asks for nothing.
            }

            var missing = await this.MissingAsync(process, way, all, item, last, null, cancellationToken);
            if (missing.Count > 0)
            {
                await this.NoteAsync(item, string.Join(" ", missing), cancellationToken);
                return false;
            }

            await this.PutAsync(backlog, item, process, process.Find(next)!, system, cancellationToken);
            return true;
        }

        foreach (var move in process.From(state.Id).Where(m => m.IsAutomatic))
        {
            if ((await this.MissingAsync(process, move, all, item, last, null, cancellationToken)).Count == 0)
            {
                await this.PutAsync(backlog, item, process, process.Find(move.To)!, system, cancellationToken);
                return true;
            }
        }

        return false;
    }

    private async Task<IReadOnlyList<string>> MissingAsync(
        ProcessDefinition process, ProcessMove move, IReadOnlyList<BacklogItem> all, BacklogItem item, WorkflowRun? run, string? person, CancellationToken cancellationToken)
    {
        var target = process.Find(move.To)!;
        var full = target.Limit is { } limit && all.Count(i => i.Id != item.Id && PhaseOf(process, i).Id == target.Id) >= limit;
        var missing = await rules.CheckAsync(move.Rules, new RuleCase(process, item, all, person, run, string.Empty, this.Today), cancellationToken);
        return full ? [.. missing, $"'{target.Title}' is full ({target.Limit})."] : missing;
    }

    /// <summary>The task of a ticket, its run since it came into this state, and its last run at all.</summary>
    private async Task<(TaskItem? Task, WorkflowRun? Run, WorkflowRun? Last)> RunOfAsync(BacklogItem item, CancellationToken cancellationToken)
    {
        var task = await runs.GetTaskForBacklogItemAsync(item.Id, cancellationToken);
        var run = task is null ? null : await runs.GetLatestRunAsync(task.Id, cancellationToken);
        return (task, run is not null && item.PhaseSince is { } since && run.StartedAt < since && run.State is RunState.Completed or RunState.Failed ? null : run, run);
    }

    /// <returns>Why it did not start, or null.</returns>
    private async Task<string?> StartAsync(Guid projectId, ProcessState state, BacklogItem item, TaskItem? task, CancellationToken cancellationToken)
    {
        Guid? id;
        if (state.WorkflowFor(item.ItemTypeName) is { } name)
        {
            id = (await workflows.ListAsync(cancellationToken)).Where(w => (w.ProjectId is null || w.ProjectId == projectId) && w.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(w => w.ProjectId.HasValue).FirstOrDefault()?.Id;
            if (id is null)
            {
                return $"There is no workflow '{name}'.";
            }
        }
        else if ((id = await projects.ResolveWorkflowIdAsync(item.Id, cancellationToken)) is null)
        {
            return "No workflow is chosen for this ticket.";
        }

        try
        {
            if (task is null)
            {
                task = BacklogTaskAutomation.NewTask(projectId, item, id.Value);
                await runs.AddTaskAsync(task, cancellationToken);
            }
            else if (task.WorkflowId != id)
            {
                await runs.UpdateTaskWorkflowAsync(task.Id, id.Value, cancellationToken);
            }

            await orchestration.StartRunAsync(task.Id, cancellationToken);
            await runs.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);
            return null;
        }
        catch (Exception e) when (e is Inference.WorkflowInferenceException or InvalidOperationException or WorkflowParseException && !cancellationToken.IsCancellationRequested)
        {
            return e.Message;
        }
    }

    private async Task PutAsync(ProjectBacklog backlog, BacklogItem item, ProcessDefinition process, ProcessState target, BacklogActor actor, CancellationToken cancellationToken)
    {
        var before = process.Find(item.Phase)?.Title;
        (item.Phase, item.PhaseSince, item.PhaseNote) = (target.Id, this.time.GetUtcNow(), null);
        await items.SavePhaseAsync(item, [BacklogDesk.Change(item, actor, "process", before, target.Title)], cancellationToken);
        var problem = await desk.UpdateTicketAsync(backlog, item, target.Is, null, actor, cancellationToken);

        // What the tracker says now is no move of somebody else.
        (item.PhaseSeen, item.PhaseNote) = (item.State, problem is null ? null : $"The tracker was not changed: {problem}");
        await items.SavePhaseAsync(item, [], cancellationToken);
    }

    private async Task NoteAsync(BacklogItem item, string? note, CancellationToken cancellationToken)
    {
        note = BacklogMirror.Truncate(note, 1000);
        if (item.PhaseNote != note)
        {
            item.PhaseNote = note;
            await items.SavePhaseAsync(item, [], cancellationToken);
        }
    }
}
