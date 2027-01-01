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

    public async Task AddAsync(WorkflowDefinition workflow, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Workflows.Add(workflow);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(WorkflowDefinition workflow, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Workflows.FirstOrDefaultAsync(w => w.Id == workflow.Id, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Workflow '{workflow.Id}' does not exist.");
        }

        tracked.Name = workflow.Name;
        tracked.Description = workflow.Description;
        tracked.Version = workflow.Version;
        tracked.Yaml = workflow.Yaml;
        tracked.WorkflowId = workflow.WorkflowId;
        tracked.Title = workflow.Title;
        tracked.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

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
