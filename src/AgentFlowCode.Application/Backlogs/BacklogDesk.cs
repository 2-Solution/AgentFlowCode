namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Logging;

/// <summary>
/// The only way to change a backlog (ADR 0045): checks the rule, changes the
/// item here, changes the ticket where that is switched on, and records it.
/// </summary>
public sealed class BacklogDesk(
    IBacklogItemStore items, IBacklogPlanStore plans, ITrackers trackers, IRunPersistence tasks, IProjectStore projects, ILogger<BacklogDesk> logger)
{
    private const string WavePrefix = "wave-";
    private const string PersonLabel = "by-person";
    private const string AgentsLabel = "by-agents";

    public IBacklogPlanStore Plans => plans;

    /// <summary>Writes a plan into the items.</summary>
    /// <returns>What did not work, one line each.</returns>
    public async Task<IReadOnlyList<string>> ApplyPlanAsync(
        ProjectBacklog backlog, IReadOnlyList<PlanEntry> plan, BacklogActor actor, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var ordered = new List<string>();
        for (var i = 0; i < plan.Count; i++)
        {
            var entry = plan[i];
            if (await items.GetAsync(entry.ItemId, cancellationToken) is not { } item || item.BacklogId != backlog.Id)
            {
                problems.Add($"{entry.Item} no longer exists.");
                continue;
            }

            var problem = await this.PlanItemAsync(backlog, item, entry, i + 1, actor, cancellationToken);
            if (problem is not null)
            {
                problems.Add($"{entry.Item}: {problem}");
            }
            else if (item.ExternalId is not null)
            {
                ordered.Add(item.ExternalId);
            }
        }

        if (Writes(backlog) && ordered.Count > 1)
        {
            var problem = await this.TryAsync(async () =>
            {
                if (!await trackers.For(backlog).OrderAsync(ordered, cancellationToken))
                {
                    logger.LogInformation("The tracker of backlog {BacklogId} has no order; it is kept here only", backlog.Id);
                }
            });
            if (problem is not null)
            {
                problems.Add($"The order did not reach the tracker: {problem}");
            }
        }

        return problems;
    }

    /// <returns>What did not work, or null.</returns>
    public async Task<string?> PlanItemAsync(
        ProjectBacklog backlog, BacklogItem item, PlanEntry entry, int? rank, BacklogActor actor, CancellationToken cancellationToken)
    {
        var changes = new List<BacklogChange>();
        void Note(string what, object? before, object? after)
        {
            if (!Equals(before, after))
            {
                changes.Add(Change(item, actor, what, before?.ToString(), after?.ToString()));
            }
        }

        if (BacklogRules.WhyNot(actor, BacklogAct.Plan, item.Id) is { } refused)
        {
            await plans.AddChangesAsync([Change(item, actor, "plan", null, null, $"Refused: {refused}")], cancellationToken);
            return refused;
        }

        var names = (await items.ListAsync(item.BacklogId, cancellationToken)).ToDictionary(i => i.Id, BacklogPlan.KeyOf);
        string? Keys(IEnumerable<Guid> ids) => string.Join(", ", ids.Select(d => names.GetValueOrDefault(d, "?"))) is { Length: > 0 } text ? text : null;
        var labels = entry.Labels.Except(item.Labels, StringComparer.OrdinalIgnoreCase).ToList();
        Note("order", item.Rank, rank);
        int? planned = entry.Wave == 0 ? null : entry.Wave;
        Note("wave", item.Wave, planned);
        Note("waits for", Keys(item.DependsOn), Keys(entry.DependsOn));
        Note("done by", Worker(item.WorkedBy, item.AssignedTo), Worker(entry.By, entry.AssignedTo));
        if (item.WorkflowId != entry.WorkflowId)
        {
            changes.Add(Change(item, actor, "workflow", item.WorkflowId is null ? "the usual one" : "another one", entry.WorkflowId is null ? "the usual one" : "chosen for this item"));
        }

        var add = labels.ToList();
        var remove = new List<string>();
        var hasLabels = !Writes(backlog) || backlog.SourceType.HasLabels();
        if (Writes(backlog) && hasLabels)
        {
            var wave = planned is null ? null : WavePrefix + planned;
            var (by, not) = entry.By == BacklogWorker.Person ? (PersonLabel, AgentsLabel) : (AgentsLabel, PersonLabel);
            add.AddRange(new[] { wave, by }.OfType<string>().Except(item.Labels, StringComparer.OrdinalIgnoreCase));
            remove.AddRange(item.Labels.Where(l => l != wave && ((l.StartsWith(WavePrefix, StringComparison.Ordinal) && int.TryParse(l[WavePrefix.Length..], out _)) || l == not)));
        }

        var isRemote = item.ExternalId is not null;
        string? problem = null;
        if (isRemote && (Writes(backlog) ? add.Count + remove.Count > 0 : add.Count > 0))
        {
            problem = !hasLabels ? "the tracker has no labels"
                : Writes(backlog)
                ? await this.TryAsync(() => trackers.For(backlog).ChangeLabelsAsync(item.ExternalId!, add, remove, cancellationToken))
                : "labels belong to the tracker, and writing there is switched off";
            changes.Add(Change(
                item, actor, "labels", remove.Count > 0 ? "- " + string.Join(", ", remove) : null, add.Count > 0 ? "+ " + string.Join(", ", add) : null, problem));
        }
        else if (!isRemote)
        {
            Note("labels", null, labels.Count > 0 ? "+ " + string.Join(", ", labels) : null);
        }

        if (problem is null)
        {
            item.Labels = [.. item.Labels.Except(remove), .. isRemote ? add : labels];
        }

        item.Rank = rank;
        item.Wave = planned;
        item.DependsOn = [.. entry.DependsOn];
        item.WorkedBy = entry.By;
        item.AssignedTo = entry.AssignedTo;
        item.WorkflowId = entry.WorkflowId;
        await items.UpdateAsync(item, changes, cancellationToken);

        // The next run of the item takes the new workflow; a run that goes on keeps its own.
        if (await tasks.GetTaskForBacklogItemAsync(item.Id, cancellationToken) is { } task
            && await projects.ResolveWorkflowIdAsync(item.Id, cancellationToken) is { } workflow && workflow != task.WorkflowId)
        {
            await tasks.UpdateTaskWorkflowAsync(task.Id, workflow, cancellationToken);
        }

        return problem;
    }

    /// <summary>A person changes what an item of an own backlog says; that of a tracker is changed there.</summary>
    public async Task EditAsync(BacklogItem item, string title, string? description, string type, Guid? parent, BacklogActor actor, CancellationToken cancellationToken)
    {
        var changes = new List<BacklogChange>();
        if (item.Title != title)
        {
            changes.Add(Change(item, actor, "title", item.Title, title));
        }

        if (item.Description != description)
        {
            changes.Add(Change(item, actor, "description", null, $"{description?.Length ?? 0} characters"));
        }

        if (item.ItemTypeName != type)
        {
            changes.Add(Change(item, actor, "type", item.ItemTypeName, type));
        }

        if (item.ParentId != parent)
        {
            var names = (await items.ListAsync(item.BacklogId, cancellationToken)).ToDictionary(i => i.Id, BacklogPlan.KeyOf);
            changes.Add(Change(item, actor, "part of", item.ParentId is { } before ? names.GetValueOrDefault(before) : null, parent is { } after ? names.GetValueOrDefault(after) : null));
        }

        (item.Title, item.Description, item.ItemTypeName, item.ParentId) = (title, description, type, parent);
        await items.UpdateAsync(item, changes, cancellationToken);
    }

    /// <summary>Sets the state of a ticket and comments on it.</summary>
    /// <returns>What did not work, or null.</returns>
    public async Task<string?> UpdateTicketAsync(
        ProjectBacklog backlog, BacklogItem item, BacklogItemState? state, string? comment, BacklogActor actor, CancellationToken cancellationToken)
    {
        var isRemote = item.ExternalId is not null;
        var wishes = new List<(BacklogAct Act, string What, string? Before, string? After, Func<Task> Write)>();
        if (state is { } wanted && wanted != item.State)
        {
            wishes.Add((BacklogAct.State, "state", item.State.ToString(), wanted.ToString(), () => trackers.For(backlog).SetStateAsync(item.ExternalId!, wanted, cancellationToken)));
        }

        if (!string.IsNullOrWhiteSpace(comment) && isRemote)
        {
            wishes.Add((BacklogAct.Comment, "comment", null, $"{comment.Length} characters", () => trackers.For(backlog).CommentAsync(item.ExternalId!, comment, cancellationToken)));
        }

        string? first = null;
        foreach (var (act, what, before, after, write) in wishes)
        {
            var problem = BacklogRules.WhyNot(actor, act, item.Id) is { } refused ? $"Refused: {refused}"
                : !isRemote ? null
                : !backlog.WritesBack ? "writing to the tracker is switched off for this backlog"
                : await this.TryAsync(write);
            var change = Change(item, actor, what, before, after, problem);
            if (problem is null && act == BacklogAct.State)
            {
                item.State = state!.Value;
                await items.UpdateAsync(item, [change], cancellationToken);
            }
            else
            {
                await plans.AddChangesAsync([change], cancellationToken);
            }

            first ??= problem;
        }

        return first;
    }

    /// <summary>For reading only; what changes goes through here.</summary>
    public ITracker ReadingAt(ProjectBacklog backlog) => trackers.ForReading(backlog);

    /// <summary>An agent comments on the ticket of its run, or on one linked with it.</summary>
    /// <param name="item">The ticket of the run; the record is kept there.</param>
    /// <returns>What did not work, or null.</returns>
    public async Task<string?> CommentAsync(ProjectBacklog backlog, BacklogItem item, string key, string text, BacklogActor actor, CancellationToken cancellationToken)
    {
        var problem = BacklogRules.WhyNot(actor, BacklogAct.Comment, item.Id) is { } refused ? $"Refused: {refused}"
            : !backlog.WritesBack ? "writing to the tracker is switched off for this backlog"
            : await this.TryAsync(() => trackers.For(backlog).CommentAsync(key, text, cancellationToken));
        await plans.AddChangesAsync([Change(item, actor, "comment", null, $"{text.Length} characters on {key}", problem)], cancellationToken);
        return problem;
    }

    private static bool Writes(ProjectBacklog backlog) => backlog is { WritesBack: true, SourceType: not BacklogSourceType.Local };

    private static string Worker(BacklogWorker worker, string? name) => worker == BacklogWorker.Agents ? "agents" : name is null ? "a person" : $"a person ({name})";

    internal static BacklogChange Change(BacklogItem item, BacklogActor actor, string what, string? before, string? after, string? problem = null) => new()
    {
        BacklogId = item.BacklogId, ItemId = item.Id, ItemTitle = item.Title, RunId = actor.RunId, By = actor.Name,
        What = what, Before = before, After = after, Problem = problem is { Length: > 1000 } ? problem[..1000] : problem,
    };

    private async Task<string?> TryAsync(Func<Task> write)
    {
        try
        {
            await write();
            return null;
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or TaskCanceledException { InnerException: TimeoutException })
        {
            logger.LogWarning(e, "The tracker did not take a change");
            return e.Message;
        }
    }
}
