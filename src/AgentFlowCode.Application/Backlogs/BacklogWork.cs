namespace AgentFlowCode.Application.Backlogs;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

/// <summary>Services behind the steps that work on a backlog.</summary>
public sealed record BacklogServices(BacklogDesk Desk, BacklogMirror Mirror, IBacklogItemStore Items, IProjectStore Projects, IWorkflowStore Workflows, IRunPersistence Runs)
{
    /// <summary>Reading a tracker again while a wave waits for a person.</summary>
    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// The backlog side of one run: the items it was started for, and what its
/// steps may do with them (ADR 0045, 0046).
/// </summary>
/// <param name="items">The ticket of the run, or the items of a run over a backlog.</param>
/// <param name="briefing">The list for a triage; empty for a run on one ticket.</param>
/// <param name="startRun">Starts the run of a task.</param>
public sealed class BacklogWork(
    Guid runId, ProjectBacklog backlog, IReadOnlyCollection<Guid> items, string briefing, BacklogServices services, Func<Guid, CancellationToken, Task> startRun)
{
    public string Briefing => briefing;

    /// <summary>The repositories its tickets are about.</summary>
    public IReadOnlyList<Guid> RepositoryIds { get; } = [.. backlog.Repositories.Select(r => r.Id)];

    /// <summary>The tools for its ticket; null for a run without one.</summary>
    public async Task<IStepTools?> ToolsAsync(string stepId, bool mayRead, bool mayComment, CancellationToken cancellationToken) =>
        (mayRead || mayComment) && items.Count == 1 && await services.Items.GetAsync(items.First(), cancellationToken) is { } item
            ? new TicketTools(backlog, item, services, new BacklogActor(AgentTool.Comment, stepId, runId, items), mayRead, mayComment) : null;

    /// <summary>Why a step with these tools cannot do its work here, or null.</summary>
    public string? WhyNoTools(bool mayRead, bool mayComment) =>
        mayComment && backlog.SourceType != BacklogSourceType.Local && !backlog.SourceType.Can(TrackerAbility.WriteComment) ? $"{backlog.SourceType} takes no comments"
        : mayComment && backlog is { WritesBack: false, SourceType: not BacklogSourceType.Local } ? $"writing to the tracker is switched off for the backlog '{backlog.Name}'"
        : mayRead && !backlog.SourceType.Can(TrackerAbility.ReadTicket) ? $"tickets of {backlog.SourceType} cannot be read"
        : null;

    /// <summary>Keeps the proposal in the answer of a triage.</summary>
    public async Task ProposeAsync(string answer, CancellationToken cancellationToken)
    {
        // A resumed run reads its old answers again; what a person changed since stays.
        var print = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(answer)))[..16];
        var proposal = await services.Desk.Plans.GetProposalAsync(runId, cancellationToken) ?? new BacklogProposal { RunId = runId };
        if (proposal.Source.Contains(print, StringComparison.Ordinal))
        {
            return;
        }

        var json = BacklogPlan.Extract(answer) ?? throw new InvalidOperationException("The triage gave no plan: the block 'backlog-plan' is missing.");
        var (entries, notes) = BacklogPlan.Read(json, await this.ItemsAsync(cancellationToken), await this.TicketWorkflowsAsync(cancellationToken));
        proposal.Source = $"{proposal.Source} {print}".Trim();
        proposal.EntriesJson = JsonSerializer.Serialize(entries);
        proposal.Notes = [.. notes.Take(100)];
        proposal.ChangedBy = null;
        proposal.AppliedAt = null;
        await services.Desk.Plans.SaveProposalAsync(proposal, cancellationToken);
    }

    public async Task<string> ApplyPlanAsync(string stepId, CancellationToken cancellationToken)
    {
        var proposal = await services.Desk.Plans.GetProposalAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException("There is no plan to apply; a triage step has to come before.");
        var entries = JsonSerializer.Deserialize<List<PlanEntry>>(proposal.EntriesJson)!;
        var problems = await services.Desk.ApplyPlanAsync(
            backlog, entries, new BacklogActor(StepCatalog.ApplyPlan, stepId, runId, items), cancellationToken);
        proposal.AppliedAt = DateTimeOffset.UtcNow;
        await services.Desk.Plans.SaveProposalAsync(proposal, cancellationToken);
        return $"{entries.Count} items are planned in {entries.Select(e => e.Wave).Distinct().Count()} waves.{Lines(problems)}";
    }

    public async Task<string> UpdateTicketAsync(string stepId, BacklogItemState? state, string? comment, CancellationToken cancellationToken)
    {
        if (items.Count != 1 || await services.Items.GetAsync(items.First(), cancellationToken) is not { } item)
        {
            return "This run has no ticket to update.";
        }

        var problem = await services.Desk.UpdateTicketAsync(
            backlog, item, backlog.ProcessId is null ? state : null /* the process moves it (ADR 0068) */, comment, new BacklogActor(StepCatalog.UpdateTicket, stepId, runId, items), cancellationToken);
        return problem is null ? $"{BacklogPlan.KeyOf(item)} is up to date." : $"{BacklogPlan.KeyOf(item)} was not fully updated: {problem}.";
    }

    /// <summary>
    /// Works off the waves: starts the items the agents do, waits for them and
    /// for the persons, and goes on with the next wave.
    /// </summary>
    /// <returns>What is missing when nothing can go on, or null when all is done.</returns>
    public async Task<(string Text, string? Stuck)> RunWavesAsync(int limit, CancellationToken cancellationToken)
    {
        var begun = DateTimeOffset.UtcNow;
        var refreshed = begun;
        var refused = new Dictionary<Guid, string>();
        while (true)
        {
            var all = (await services.Items.ListAsync(backlog.Id, cancellationToken)).ToDictionary(i => i.Id);
            var mine = new List<(BacklogItem Item, Progress Progress)>();
            foreach (var item in all.Values.Where(i => items.Contains(i.Id)).OrderBy(i => i.Rank ?? int.MaxValue).ThenBy(i => i.CreatedAt))
            {
                mine.Add((item, refused.ContainsKey(item.Id) && item.WorkedBy == BacklogWorker.Agents ? Progress.Failed : await this.ProgressAsync(item, begun, cancellationToken)));
            }

            if (mine.TrueForAll(m => m.Progress == Progress.Done))
            {
                return ($"All {mine.Count} items are done.", null);
            }

            var wave = mine.Where(m => m.Progress != Progress.Done).Min(m => m.Item.Wave ?? int.MaxValue);
            var current = mine.Where(m => (m.Item.Wave ?? int.MaxValue) == wave).ToList();
            var done = mine.Where(m => m.Progress == Progress.Done).Select(m => m.Item.Id).ToHashSet();
            bool IsFree(BacklogItem item) => item.DependsOn.TrueForAll(d => done.Contains(d) || !all.TryGetValue(d, out var other) || other.State is BacklogItemState.Done or BacklogItemState.Closed);
            var running = mine.Count(m => m.Progress == Progress.Running);
            var started = false;
            foreach (var (item, _) in current.Where(m => m.Progress == Progress.Ready && IsFree(m.Item)))
            {
                if (running >= limit)
                {
                    break;
                }

                if (await this.StartAsync(item, cancellationToken) is { } reason)
                {
                    refused[item.Id] = reason;
                }
                else
                {
                    running++;
                }

                started = true;
            }

            var waitsForPerson = current.Exists(m => m.Progress == Progress.Person && IsFree(m.Item));
            if (!started && running == 0 && !waitsForPerson)
            {
                var left = current.Where(m => m.Progress != Progress.Done).Select(m =>
                    $"- {BacklogPlan.KeyOf(m.Item)} {m.Item.Title}: {refused.GetValueOrDefault(m.Item.Id) ?? (m.Progress == Progress.Failed ? "its run failed" : "waits for an item that is not done")}");
                return ($"Wave {(wave == int.MaxValue ? "without a number" : wave)} cannot be finished.", string.Join('\n', left));
            }

            if (waitsForPerson && DateTimeOffset.UtcNow - refreshed > services.RefreshInterval)
            {
                refreshed = DateTimeOffset.UtcNow;
                await services.Mirror.RefreshAsync(backlog, cancellationToken); // The person may close the ticket in the tracker.
            }

            await Task.Delay(services.PollInterval, cancellationToken);
        }
    }

    private enum Progress
    {
        Ready,
        Person,
        Running,
        Failed,
        Done,
    }

    private async Task<Progress> ProgressAsync(BacklogItem item, DateTimeOffset begun, CancellationToken cancellationToken)
    {
        if (item.State is BacklogItemState.Done or BacklogItemState.Closed)
        {
            return Progress.Done;
        }

        var task = await services.Runs.GetTaskForBacklogItemAsync(item.Id, cancellationToken);
        var run = task is null ? null : await services.Runs.GetLatestRunAsync(task.Id, cancellationToken);
        return run switch
        {
            { State: not (RunState.Completed or RunState.Failed) } => Progress.Running, // Also when a person took over meanwhile.
            _ when item.WorkedBy == BacklogWorker.Person => Progress.Person,
            { State: RunState.Completed } => Progress.Done,
            { State: RunState.Failed } when run.CompletedAt >= begun => Progress.Failed,
            _ => Progress.Ready, // An older failure gets another try.
        };
    }

    /// <returns>Why it did not start, or null.</returns>
    private async Task<string?> StartAsync(BacklogItem item, CancellationToken cancellationToken)
    {
        if (await services.Projects.ResolveWorkflowIdAsync(item.Id, cancellationToken) is not { } workflowId
            || await services.Workflows.GetAsync(workflowId, cancellationToken) is not { } workflow)
        {
            return "no workflow is chosen for it";
        }

        if (IsForBacklog(workflow))
        {
            return $"the workflow '{workflow.Name}' is for a whole backlog";
        }

        try
        {
            var task = await services.Runs.GetTaskForBacklogItemAsync(item.Id, cancellationToken);
            if (task is null)
            {
                task = BacklogTaskAutomation.NewTask(backlog.ProjectId, item, workflowId);
                await services.Runs.AddTaskAsync(task, cancellationToken);
            }

            await startRun(task.Id, cancellationToken);
            await services.Runs.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);
            return null;
        }
        catch (Exception e) when (e is Inference.WorkflowInferenceException or InvalidOperationException or WorkflowParseException)
        {
            return e.Message;
        }
    }

    public static bool IsForBacklog(WorkflowDefinition workflow) =>
        workflow.Yaml.Contains(WorkflowSpec.OnBacklog, StringComparison.Ordinal) && new WorkflowYamlParser().Parse(workflow.Yaml).Trigger.Kind == WorkflowSpec.OnBacklog;

    private async Task<IReadOnlyList<BacklogItem>> ItemsAsync(CancellationToken cancellationToken) =>
        [.. (await services.Items.ListAsync(backlog.Id, cancellationToken)).Where(i => items.Contains(i.Id))];

    private async Task<IReadOnlyList<WorkflowDefinition>> TicketWorkflowsAsync(CancellationToken cancellationToken) =>
        TicketWorkflows(await services.Workflows.ListAsync(cancellationToken), backlog.ProjectId);

    /// <summary>The workflows an item of this project can have.</summary>
    public static IReadOnlyList<WorkflowDefinition> TicketWorkflows(IEnumerable<WorkflowDefinition> all, Guid projectId) =>
        [.. all.Where(w => (w.ProjectId is null || w.ProjectId == projectId) && !IsForBacklog(w))];

    private static string Lines(IReadOnlyList<string> problems) => problems.Count == 0 ? string.Empty : "\n" + string.Join('\n', problems.Select(p => "- " + p));
}
