namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core implementation of <see cref="IRunPersistence"/>; each call uses a
/// fresh <see cref="AgentFlowDbContext"/> (via <c>IDbContextFactory</c>) so it
/// is safe to call from background orchestration loops and request handlers.
/// </summary>
public sealed class EfRunPersistence(IDbContextFactory<AgentFlowDbContext> contextFactory)
    : IRunPersistence
{
    public async Task<TaskItem?> GetTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tasks
            .Include(t => t.Workflow)
            .Include(t => t.Project!).ThenInclude(p => p.Repositories)
            .Include(t => t.BacklogItem)
            .FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
    }

    public async Task<IReadOnlyList<TaskItem>> ListTasksAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tasks = await db.Tasks
            .Include(t => t.Workflow)
            .Include(t => t.Project)
            .Include(t => t.BacklogItem)
            .ToListAsync(cancellationToken);

        // SQLite cannot translate ORDER BY on DateTimeOffset, so sort client-side
        // (task counts are small; PostgreSQL would accept the database-side sort).
        return tasks
            .OrderByDescending(t => t.CreatedAt)
            .ToList();
    }

    public async Task AddTaskAsync(TaskItem task, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Tasks.Add(task);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<TaskItem?> GetTaskForBacklogItemAsync(Guid backlogItemId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tasks
            .Include(t => t.Workflow)
            .Include(t => t.Project)
            .Include(t => t.BacklogItem)
            .FirstOrDefaultAsync(t => t.BacklogItemId == backlogItemId, cancellationToken);
    }

    public async Task SetStartedByAsync(Guid taskId, string? startedBy, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Tasks.Where(t => t.Id == taskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.StartedBy, startedBy), cancellationToken);
    }

    public async Task SetBaseBranchAsync(Guid taskId, string? branch, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Tasks.Where(t => t.Id == taskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.BaseBranch, branch), cancellationToken);
    }

    public async Task UpdateTaskStateAsync(Guid taskId, TaskItemState state, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Tasks.FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Task '{taskId}' does not exist.");
        }

        tracked.State = state;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectRun>> ListProjectRunsAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var runs = await db.WorkflowRuns.AsNoTracking()
            .Join(db.Tasks.Where(t => t.ProjectId == projectId), r => r.TaskId, t => t.Id, (r, t) => new ProjectRun(r.Id, t.Id, t.Title, r.State, r.StartedAt))
            .ToListAsync(cancellationToken);
        return [.. runs.OrderByDescending(r => r.StartedAt)];
    }

    public async Task<IReadOnlyList<OpenRun>> ListOpenProjectRunsAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var runs = await db.WorkflowRuns.AsNoTracking().Where(r => r.State != RunState.Completed && r.State != RunState.Failed)
            .Join(db.Tasks.Where(t => t.ProjectId == projectId), r => r.TaskId, t => t.Id, (r, t) => new { r.Id, r.TaskId, t.WorkflowId, t.Title, r.State, r.WorkflowYaml })
            .ToListAsync(cancellationToken);
        var ids = runs.Select(r => r.Id).ToList();
        var steps = (await db.NodeRuns.AsNoTracking().Where(n => ids.Contains(n.RunId)).Select(n => new { n.RunId, n.NodeId, n.State }).ToListAsync(cancellationToken))
            .ToLookup(n => n.RunId);
        return [.. runs.Select(r => new OpenRun(r.Id, r.TaskId, r.WorkflowId, r.Title, r.State, r.WorkflowYaml,
            steps[r.Id].GroupBy(n => n.NodeId).ToDictionary(g => g.Key, g => g.Last().State)))];
    }

    public async Task<IReadOnlyList<RunListEntry>> ListRunsAsync(Guid? projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var runs = await db.WorkflowRuns.AsNoTracking()
            .Join(db.Tasks.Where(t => projectId == null || t.ProjectId == projectId), r => r.TaskId, t => t.Id, (r, t) => new RunListEntry(
                r.Id, t.Id, t.Title, t.BacklogItem!.ExternalId, t.Project!.Name, t.Workflow!.Title ?? t.Workflow.Name, r.State, r.StartedAt, r.CompletedAt) { ProjectId = t.ProjectId })
            .ToListAsync(cancellationToken);

        // SQLite orders no points in time.
        return [.. runs.GroupBy(r => r.TaskId).SelectMany(g => g.OrderBy(r => r.StartedAt).Select((r, i) => r with { Number = i + 1, Of = g.Count() })).OrderByDescending(r => r.StartedAt)];
    }

    public async Task<IReadOnlyDictionary<Guid, TaskProgress>> ListRunProgressAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var runs = await db.WorkflowRuns.AsNoTracking().Where(r => runIds.Contains(r.Id)).Select(r => new WorkflowRun
        {
            Id = r.Id, State = r.State, CurrentNodeId = r.CurrentNodeId, StartedAt = r.StartedAt, CompletedAt = r.CompletedAt,
            NodeRuns = r.NodeRuns.Select(n => new NodeRun { NodeId = n.NodeId, Title = n.Title, State = n.State, StartedAt = n.StartedAt }).ToList(),
        }).ToListAsync(cancellationToken);
        return runs.ToDictionary(r => r.Id, TaskProgress.Of);
    }

    public async Task<IReadOnlyDictionary<Guid, TaskProgress>> ListProgressAsync(CancellationToken cancellationToken = default)
    {
        // Without outputs and events: this is read again every few seconds.
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var runs = await db.WorkflowRuns.AsNoTracking().Select(r => new WorkflowRun
        {
            Id = r.Id, TaskId = r.TaskId, State = r.State, CurrentNodeId = r.CurrentNodeId, StartedAt = r.StartedAt, CompletedAt = r.CompletedAt,
        }).ToListAsync(cancellationToken);
        var latest = runs.GroupBy(r => r.TaskId).Select(g => g.MaxBy(r => r.StartedAt)!).ToDictionary(r => r.Id);
        var open = latest.Values.Where(r => r.State != RunState.Completed).Select(r => r.Id).ToList();
        foreach (var node in await db.NodeRuns.AsNoTracking().Where(n => open.Contains(n.RunId)).Select(n => new NodeRun
        {
            RunId = n.RunId, NodeId = n.NodeId, Title = n.Title, State = n.State, StartedAt = n.StartedAt,
        }).ToListAsync(cancellationToken))
        {
            latest[node.RunId].NodeRuns.Add(node);
        }

        return latest.Values.ToDictionary(r => r.TaskId, TaskProgress.Of);
    }

    public async Task<IReadOnlyDictionary<Guid, (Guid TaskId, RunState? State)>> ListItemRunsAsync(
        IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tasks = await db.Tasks.Where(t => t.BacklogItemId != null && itemIds.Contains(t.BacklogItemId.Value))
            .Select(t => new { ItemId = t.BacklogItemId!.Value, t.Id, Runs = t.Runs.Select(r => new { r.State, r.StartedAt }).ToList() })
            .ToListAsync(cancellationToken);
        return tasks.ToDictionary(t => t.ItemId, t => (t.Id, t.Runs.OrderByDescending(r => r.StartedAt).FirstOrDefault()?.State));
    }

    public async Task UpdateTaskWorkflowAsync(Guid taskId, Guid workflowId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Tasks.Where(t => t.Id == taskId).ExecuteUpdateAsync(t => t.SetProperty(x => x.WorkflowId, workflowId), cancellationToken);
    }

    public async Task<WorkflowRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await IncludeChildren(db.WorkflowRuns)
            .FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
    }

    public async Task<WorkflowRun?> GetLatestRunAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var runs = await IncludeChildren(db.WorkflowRuns)
            .Where(r => r.TaskId == taskId)
            .ToListAsync(cancellationToken);

        // SQLite cannot translate ORDER BY on DateTimeOffset, so sort client-side.
        return runs
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefault();
    }

    public async Task AddRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.WorkflowRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await IncludeChildren(db.WorkflowRuns)
            .FirstOrDefaultAsync(r => r.Id == run.Id, cancellationToken);

        if (tracked is null)
        {
            // Run not persisted yet: store the whole aggregate.
            db.WorkflowRuns.Add(run);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        // Scalars of the run.
        tracked.State = run.State;
        tracked.CurrentNodeId = run.CurrentNodeId;
        tracked.CompletedAt = run.CompletedAt;
        tracked.FinalOutput = run.FinalOutput;
        tracked.ErrorMessage = run.ErrorMessage;

        // Node runs: update existing, add new.
        foreach (var node in run.NodeRuns)
        {
            var trackedNode = tracked.NodeRuns.FirstOrDefault(n => n.Id == node.Id);
            if (trackedNode is null)
            {
                db.NodeRuns.Add(node);
            }
            else
            {
                trackedNode.State = node.State;
                trackedNode.Iteration = node.Iteration;
                trackedNode.StartedAt = node.StartedAt;
                trackedNode.CompletedAt = node.CompletedAt;
                trackedNode.Output = node.Output;
                trackedNode.ErrorMessage = node.ErrorMessage;
                trackedNode.Title = node.Title;
                trackedNode.Role = node.Role;
            }
        }

        // Questions and events: append-only, add everything not yet persisted.
        foreach (var question in run.Questions)
        {
            if (tracked.Questions.All(q => q.Id != question.Id))
            {
                db.AgentQuestions.Add(question);
            }
            else
            {
                var trackedQuestion = tracked.Questions.First(q => q.Id == question.Id);
                trackedQuestion.Answer = question.Answer;
                trackedQuestion.AnsweredBy = question.AnsweredBy;
                trackedQuestion.AnsweredById = question.AnsweredById;
                trackedQuestion.AnsweredAt = question.AnsweredAt;
                trackedQuestion.AutoAnswered = question.AutoAnswered;
            }
        }

        foreach (var evt in run.Events)
        {
            if (tracked.Events.All(e => e.Id != evt.Id))
            {
                db.RunEvents.Add(evt);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListOpenRunsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var open = await db.WorkflowRuns
            .Where(r => r.State != RunState.Completed && r.State != RunState.Failed)
            .Select(r => new { r.Id, r.StartedAt })
            .ToListAsync(cancellationToken);
        return [.. open.OrderBy(r => r.StartedAt).Select(r => r.Id)];
    }

    public async Task AddStepAsync(RunStep step, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.RunSteps.Add(step);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RunStep>> ListStepsAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var steps = await db.RunSteps.AsNoTracking().Where(s => s.RunId == runId).ToListAsync(cancellationToken);
        return [.. steps.OrderBy(s => s.CompletedAt)];
    }

    private static IQueryable<WorkflowRun> IncludeChildren(IQueryable<WorkflowRun> query) =>
        query
            .Include(r => r.NodeRuns)
            .Include(r => r.Questions)
            .Include(r => r.Events);
}
