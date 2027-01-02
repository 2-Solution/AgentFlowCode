namespace AgentFlowCode.Application.Events;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Logging;

/// <summary>Up to where each event of a workflow was looked at, so that a restart neither loses nor repeats one.</summary>
public interface IEventMarkStore
{
    Task<IReadOnlyDictionary<string, string>> ListAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(string key, string value, CancellationToken cancellationToken = default);

    Task DeleteAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default);
}

/// <summary>Something that happened.</summary>
/// <param name="Title">What a run that it starts is called.</param>
/// <param name="Text">What the steps get to know about it. Facts only: text others wrote is not passed on as a task.</param>
/// <param name="Cause">The run it comes from, when one is known.</param>
/// <param name="Item">The ticket it is about.</param>
/// <param name="Branch">The branch the work starts from, when it is not the usual one.</param>
/// <param name="Repository">The repository it happened in, when it is about one.</param>
public sealed record Happening(string Title, string Text, TaskItem? Cause = null, BacklogItem? Item = null, string? Branch = null, Guid? Repository = null);

/// <summary>The places events come from.</summary>
public sealed record EventSources(
    IProjectStore Projects, IWorkflowStore Workflows, IRunPersistence Runs, IStageStore Stages, IStageAccess StageAccess,
    IBacklogItemStore Items, BacklogMirror Mirror, IRepositoryBranches Branches, PullRequestDesk PullRequests);

/// <summary>
/// Starts workflows by events (ADR 0065). Everything is looked up at its source and
/// compared with a mark, so no address has to be open to the outside. The mark is
/// kept before the run starts: an event starts a workflow once, or after a crash not at all.
/// </summary>
public sealed class EventWatcher(EventSources sources, IEventMarkStore marks, IOrchestrationService orchestration, ILogger<EventWatcher> logger, TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly WorkflowYamlParser parser = new();
    private readonly Dictionary<(Guid Id, int Revision), IReadOnlyList<StartEvent>> parsed = [];
    private readonly Dictionary<Guid, DateTimeOffset> refreshed = [];

    /// <summary>How often a tracker is read again for its tickets.</summary>
    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Looks once at everything a workflow waits for.</summary>
    /// <param name="alsoOutside">False leaves out what asks other servers.</param>
    public async Task LookAsync(bool alsoOutside, CancellationToken cancellationToken)
    {
        var known = await marks.ListAsync(cancellationToken);
        var active = new HashSet<string>();
        var projects = await sources.Projects.ListAsync(cancellationToken);
        foreach (var workflow in await sources.Workflows.ListAsync(cancellationToken))
        {
            foreach (var (listed, e) in projects.Where(p => Uses(p, workflow)).SelectMany(p => this.EventsOf(workflow).Select(e => (p, e))))
            {
                var key = KeyOf(workflow, listed, e);
                active.Add(key);
                if (!alsoOutside && IsOutside(e.On))
                {
                    continue;
                }

                try
                {
                    var project = await sources.Projects.GetAsync(listed.Id, cancellationToken) ?? listed;
                    var before = known.GetValueOrDefault(key);
                    var (mark, happened) = await this.CompareAsync(project, e, before, cancellationToken);
                    if (mark != before)
                    {
                        await marks.SaveAsync(key, mark, cancellationToken);
                    }

                    // The first look only learns how things stand.
                    foreach (var happening in before is null ? [] : happened)
                    {
                        await this.StartAsync(workflow, project, e, happening, cancellationToken);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(exception, "Event {Event} of workflow {WorkflowId} could not be looked at", e.On, workflow.Id);
                }
            }
        }

        // Who takes an event out and puts it back later does not want what happened meanwhile.
        if (known.Keys.Where(k => !active.Contains(k)).ToList() is { Count: > 0 } gone)
        {
            await marks.DeleteAsync(gone, cancellationToken);
        }
    }

    /// <summary>A workflow of a project belongs there; a shared one counts where the project uses it.</summary>
    public static bool Uses(Project project, WorkflowDefinition workflow) =>
        workflow.ProjectId is { } owner ? owner == project.Id
        : project.DefaultWorkflowId == workflow.Id || project.Backlogs.Any(b => b.DefaultWorkflowId == workflow.Id || b.WorkflowMappings.Any(m => m.WorkflowId == workflow.Id));

    private static bool IsOutside(string on) => on is EventKinds.CommitsPushed or EventKinds.PullRequestOpened or EventKinds.PullRequestChanged or EventKinds.StageUnreachable;

    private static string KeyOf(WorkflowDefinition workflow, Project project, StartEvent e) => $"{workflow.Id:N}:{project.Id:N}:{Print(JsonSerializer.Serialize(e))}";

    private static string Print(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private static bool Is(string? filter, string? value) => string.IsNullOrWhiteSpace(filter) || filter.Trim().Equals(value, StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<StartEvent> EventsOf(WorkflowDefinition workflow)
    {
        if (!workflow.Yaml.Contains("events:", StringComparison.Ordinal))
        {
            return [];
        }

        if (!this.parsed.TryGetValue((workflow.Id, workflow.Revision), out var events))
        {
            try
            {
                events = this.parser.Parse(workflow.Yaml).Trigger.Events;
            }
            catch (WorkflowParseException)
            {
                events = [];
            }

            this.parsed[(workflow.Id, workflow.Revision)] = events;
        }

        return events;
    }

    // ------------------------------------------------------------ what happened since the mark

    /// <returns>The new mark, and what happened since the one before.</returns>
    public async Task<(string Mark, IReadOnlyList<Happening> Happened)> CompareAsync(Project project, StartEvent e, string? before, CancellationToken cancellationToken)
    {
        var now = this.time.GetUtcNow();
        var since = e.On is EventKinds.Schedule or EventKinds.RunFailed or EventKinds.ReleaseFailed or EventKinds.ReleaseSucceeded or EventKinds.TicketCreated
            && DateTimeOffset.TryParse(before, System.Globalization.CultureInfo.InvariantCulture, out var at) ? at : now;
        switch (e.On)
        {
            case EventKinds.Schedule:
                return EventKinds.LastDue(e, since, now) is { } due
                    ? (Stamp(now), [new Happening($"Scheduled work of {TimeZoneInfo.ConvertTime(due, EventKinds.ZoneOf(e)!):yyyy-MM-dd HH:mm}", $"Was due at {due:u} by the schedule {e.Cron}.")])
                    : (Stamp(now), []);

            case EventKinds.RunFailed:
                var failed = new List<Happening>();
                var runs = (await sources.Runs.ListRunsAsync(project.Id, cancellationToken)).Where(r => r.State == RunState.Failed && r.CompletedAt is not null).ToList();
                foreach (var run in runs.Where(r => r.CompletedAt > since).OrderBy(r => r.CompletedAt))
                {
                    failed.Add(new Happening($"Run failed: {run.Title}", $"Run: {run.RunId}\nWorkflow: {run.Workflow}\nEnded: {run.CompletedAt:u}", await sources.Runs.GetTaskAsync(run.TaskId, cancellationToken)));
                }

                return (Stamp(runs.Select(r => r.CompletedAt!.Value).Append(since).Max()), failed);

            case EventKinds.ReleaseFailed or EventKinds.ReleaseSucceeded:
                var released = new List<Happening>();
                var stages = (await sources.Stages.ListAsync(project.Id, cancellationToken)).Where(s => Is(e.Stage, s.Name)).ToDictionary(s => s.Id, s => s.Name);
                var records = (await sources.Stages.ListRecordsAsync(project.Id, cancellationToken))
                    .Where(r => r.Action == StageAction.Deploy && stages.ContainsKey(r.StageId) && r.Succeeded == (e.On == EventKinds.ReleaseSucceeded)).ToList();
                foreach (var record in records.Where(r => r.At > since).OrderBy(r => r.At))
                {
                    released.Add(new Happening(
                        $"{e.Title}: {stages[record.StageId]}", $"Stage: {stages[record.StageId]}\nCommit: {record.Commit}\nRun: {record.RunId}\nAt: {record.At:u}",
                        await sources.Runs.GetTaskAsync(record.TaskId, cancellationToken)));
                }

                return (Stamp(records.Select(r => r.At).Append(since).Max()), released);

            case EventKinds.TicketCreated or EventKinds.TicketChanged:
                return await this.CompareTicketsAsync(project, e, before, since, cancellationToken);

            case EventKinds.StageUnreachable:
                return await this.CompareStagesAsync(project, e, before, cancellationToken);

            default:
                return await this.CompareRepositoriesAsync(project, e, before, cancellationToken);
        }
    }

    private async Task<(string Mark, IReadOnlyList<Happening> Happened)> CompareTicketsAsync(Project project, StartEvent e, string? before, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var items = new List<BacklogItem>();
        foreach (var backlog in project.Backlogs)
        {
            if (this.time.GetUtcNow() - this.refreshed.GetValueOrDefault(backlog.Id) > this.RefreshInterval)
            {
                this.refreshed[backlog.Id] = this.time.GetUtcNow(); // Also when it does not answer: then later.
                await sources.Mirror.RefreshAsync(backlog, cancellationToken);
            }

            items.AddRange((await sources.Items.ListAsync(backlog.Id, cancellationToken)).Where(i => Is(e.Type, i.ItemTypeName)));
        }

        var open = items.Where(i => i.State is BacklogItemState.Open or BacklogItemState.InProgress && i.WorkedBy == BacklogWorker.Agents).ToList();
        Happening Of(BacklogItem item) => new(item.Title, item.Description ?? string.Empty, Item: item);
        if (e.On == EventKinds.TicketCreated)
        {
            return (Stamp(items.Select(i => i.CreatedAt).Append(since).Max()), [.. open.Where(i => i.CreatedAt > since).OrderBy(i => i.CreatedAt).Select(Of)]);
        }

        // The state is left out: working on a ticket changes it.
        var prints = items.ToDictionary(i => i.Id.ToString("N"), i => Print($"{i.Title}\n{i.Description}\n{i.ItemTypeName}\n{string.Join(',', i.Labels.Order())}"));
        var old = Read(before);
        return (JsonSerializer.Serialize(prints), [.. open.Where(i => old.TryGetValue(i.Id.ToString("N"), out var print) && print != prints[i.Id.ToString("N")]).Select(Of)]);
    }

    private async Task<(string Mark, IReadOnlyList<Happening> Happened)> CompareStagesAsync(Project project, StartEvent e, string? before, CancellationToken cancellationToken)
    {
        var (old, now, happened) = (Read(before), new Dictionary<string, string>(), new List<Happening>());
        foreach (var stage in (await sources.Stages.ListAsync(project.Id, cancellationToken)).Where(s => Is(e.Stage, s.Name) && (s.HealthAddress ?? s.Address) is not null))
        {
            var key = stage.Id.ToString("N");
            var state = await sources.StageAccess.LookAsync(stage, cancellationToken);
            now[key] = state.IsHealthy != false ? "up" : old.GetValueOrDefault(key) is "once" or "down" ? "down" : "once"; // One silence is no failure yet.
            if (now[key] == "down" && old.GetValueOrDefault(key) == "once")
            {
                happened.Add(new Happening($"{stage.Name} does not answer", $"Stage: {stage.Name}\nAddress: {stage.HealthAddress ?? stage.Address}"));
            }
        }

        return (JsonSerializer.Serialize(now), happened);
    }

    private async Task<(string Mark, IReadOnlyList<Happening> Happened)> CompareRepositoriesAsync(Project project, StartEvent e, string? before, CancellationToken cancellationToken)
    {
        var (old, now, happened) = (Read(before), new Dictionary<string, string>(Read(before)), new List<Happening>());
        foreach (var repository in project.Repositories.Where(r => Is(e.Repository, r.Name) && !string.IsNullOrWhiteSpace(r.Location)))
        {
            var place = RunRepository.Of(Guid.Empty, repository);
            var id = repository.Id.ToString("N");
            if (e.On == EventKinds.CommitsPushed)
            {
                if ((await sources.Branches.ListAsync(place, [], cancellationToken)).FirstOrDefault(b => b.IsDefault) is { } main)
                {
                    now[id] = main.Commit;
                    if (old.TryGetValue(id, out var last) && last != main.Commit)
                    {
                        happened.Add(new Happening(
                            $"New commits in {repository.Name}", $"Repository: {repository.Name}\nBranch: {main.Name}\nFrom: {last}\nTo: {main.Commit}", await this.CauseAsync(main.Subject, cancellationToken), Repository: repository.Id));
                    }
                }

                continue;
            }

            var page = await sources.PullRequests.ReadAsync(repository, cancellationToken);
            if (page.Problem is not null)
            {
                continue; // Looked at again the next time, with the old mark.
            }

            now[id] = "seen";
            foreach (var pull in page.PullRequests.Select(p => p.Info).Where(p => p.State == PullRequestState.Open))
            {
                var key = $"{id}/{pull.Id}";
                now[key] = pull.Commit;
                if (!old.ContainsKey(id) || pull.IsDraft)
                {
                    continue;
                }

                if (e.On == EventKinds.PullRequestOpened ? !old.ContainsKey(key) : old.TryGetValue(key, out var commit) && commit != pull.Commit)
                {
                    happened.Add(new Happening(
                        $"{e.Title}: {repository.Name} #{pull.Id}", $"Repository: {repository.Name}\nPull request: {pull.Url}\nBranch: {pull.From}\nInto: {pull.To}\nCommit: {pull.Commit}",
                        await this.CauseAsync(pull.From, cancellationToken), Branch: GitAddress.IsBranch(pull.From) ? pull.From : null, Repository: repository.Id));
                }
            }
        }

        return (JsonSerializer.Serialize(now), happened);
    }

    private static string Stamp(DateTimeOffset at) => at.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, string> Read(string? mark) => mark is ['{', ..] ? JsonSerializer.Deserialize<Dictionary<string, string>>(mark)! : [];

    /// <summary>The task whose run has its branch in this text.</summary>
    private async Task<TaskItem?> CauseAsync(string text, CancellationToken cancellationToken)
    {
        const string Start = "agentflow/";
        var at = text.IndexOf(Start, StringComparison.Ordinal);
        if (at < 0 || text.Length < at + Start.Length + 12)
        {
            return null;
        }

        var branch = text.Substring(at, Start.Length + 12);
        var run = (await sources.Runs.ListRunsAsync(null, cancellationToken)).FirstOrDefault(r => RepositoryBranch.Of(r.RunId) == branch);
        return run is null ? null : await sources.Runs.GetTaskAsync(run.TaskId, cancellationToken);
    }

    // ------------------------------------------------------------ the start

    private async Task StartAsync(WorkflowDefinition workflow, Project project, StartEvent e, Happening happening, CancellationToken cancellationToken)
    {
        if (happening.Cause is { } cause && (cause.WorkflowId == workflow.Id || cause.StartedByWorkflows.Contains(workflow.Id)))
        {
            logger.LogInformation("Workflow {WorkflowId} is not started by {Event}: it caused it itself", workflow.Id, e.On);
            return;
        }

        var task = happening.Item is { } item ? await sources.Runs.GetTaskForBacklogItemAsync(item.Id, cancellationToken) : null;
        if (task is not null && await sources.Runs.GetLatestRunAsync(task.Id, cancellationToken) is { } last
            && (e.On == EventKinds.TicketCreated || last.State is not (RunState.Completed or RunState.Failed)))
        {
            return; // The ticket is worked on already.
        }

        if (task is null)
        {
            task = happening.Item is { } ticket ? BacklogTaskAutomation.NewTask(project.Id, ticket, workflow.Id) : new TaskItem
            {
                Title = BacklogMirror.Truncate(happening.Title, BacklogTaskAutomation.MaxTaskTitleLength)!,
                Description = BacklogMirror.Truncate(happening.Text, BacklogTaskAutomation.MaxTaskDescriptionLength)!,
                ProjectId = project.Id, WorkflowId = workflow.Id, BaseBranch = happening.Branch,
            };
            task.StartedBy = e.On;
            task.StartedByWorkflows = happening.Cause is { } from ? [.. from.StartedByWorkflows, from.WorkflowId] : [];
            await sources.Runs.AddTaskAsync(task, cancellationToken);
        }
        else
        {
            await sources.Runs.UpdateTaskWorkflowAsync(task.Id, workflow.Id, cancellationToken);
            await sources.Runs.SetStartedByAsync(task.Id, e.On, cancellationToken);
        }

        logger.LogInformation("Event {Event} starts task {TaskId} with workflow {WorkflowId}", e.On, task.Id, workflow.Id);
        await orchestration.StartRunAsync(task.Id, cancellationToken);
        await sources.Runs.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);
    }
}
