namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core implementation of <see cref="IWorkflowStore"/> over the
/// <see cref="AgentFlowDbContext"/> (fresh context per call via the factory).
/// </summary>
public sealed class EfWorkflowStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IWorkflowStore
{
    public async Task<IReadOnlyList<WorkflowDefinition>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var workflows = await db.Workflows.ToListAsync(cancellationToken);
        return workflows.OrderByDescending(w => w.CreatedAt).ToList();
    }

    public async Task<WorkflowDefinition?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Workflows.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);
    }

    public async Task AddAsync(WorkflowDefinition workflow, string? changedBy = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        workflow.Revision = 1;
        db.Workflows.Add(workflow);
        db.WorkflowRevisions.Add(RevisionOf(workflow, changedBy, workflow.CreatedAt));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(
        WorkflowDefinition workflow, string? changedBy = null, int? restoredFrom = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Workflows.FirstOrDefaultAsync(w => w.Id == workflow.Id, cancellationToken)
            ?? throw new InvalidOperationException($"Workflow '{workflow.Id}' does not exist.");
        if (tracked.Revision != workflow.Revision)
        {
            return false;
        }

        if ((tracked.Name, tracked.Description, tracked.Version, tracked.Yaml)
            == (workflow.Name, workflow.Description, workflow.Version, workflow.Yaml))
        {
            return true;
        }

        if (tracked.Revision == 0)
        {
            // Older than the history: keep what is about to be replaced.
            tracked.Revision = 1;
            db.WorkflowRevisions.Add(RevisionOf(tracked, null, tracked.UpdatedAt));
        }

        tracked.Name = workflow.Name;
        tracked.Description = workflow.Description;
        tracked.Version = workflow.Version;
        tracked.Yaml = workflow.Yaml;
        tracked.WorkflowId = workflow.WorkflowId;
        tracked.Title = workflow.Title;
        tracked.UpdatedAt = DateTimeOffset.UtcNow;
        tracked.Revision++;
        var revision = RevisionOf(tracked, changedBy, tracked.UpdatedAt);
        revision.RestoredFrom = restoredFrom;
        db.WorkflowRevisions.Add(revision);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false; // Someone else saved between reading and writing.
        }

        workflow.Revision = tracked.Revision;
        workflow.UpdatedAt = tracked.UpdatedAt;
        return true;
    }

    public async Task<IReadOnlyList<WorkflowRevision>> ListRevisionsAsync(Guid workflowId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.WorkflowRevisions.AsNoTracking().Where(r => r.WorkflowId == workflowId).OrderByDescending(r => r.Number)
            .Select(r => new WorkflowRevision
            {
                WorkflowId = r.WorkflowId,
                Number = r.Number,
                Name = r.Name,
                Description = r.Description,
                Version = r.Version,
                ChangedBy = r.ChangedBy,
                ChangedAt = r.ChangedAt,
                RestoredFrom = r.RestoredFrom,
            }).ToListAsync(cancellationToken);
    }

    public async Task<WorkflowRevision?> GetRevisionAsync(Guid workflowId, int number, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.WorkflowRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.WorkflowId == workflowId && r.Number == number, cancellationToken);
    }

    private static WorkflowRevision RevisionOf(WorkflowDefinition workflow, string? changedBy, DateTimeOffset at) => new()
    {
        WorkflowId = workflow.Id,
        Number = workflow.Revision,
        Name = workflow.Name,
        Description = workflow.Description,
        Version = workflow.Version,
        Yaml = workflow.Yaml,
        ChangedBy = changedBy,
        ChangedAt = at,
    };

    public async Task<bool> SetLayoutAsync(Guid id, string? layoutJson, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Workflows.Where(w => w.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(w => w.LayoutJson, layoutJson), cancellationToken) == 1;
    }

    public async Task<WorkflowDeleteResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var referenced = await db.Tasks.AnyAsync(t => t.WorkflowId == id, cancellationToken);
        if (referenced)
        {
            return WorkflowDeleteResult.ReferencedByTasks;
        }

        var tracked = await db.Workflows.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (tracked is null)
        {
            return WorkflowDeleteResult.NotFound;
        }

        db.Workflows.Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return WorkflowDeleteResult.Deleted;
    }

}
