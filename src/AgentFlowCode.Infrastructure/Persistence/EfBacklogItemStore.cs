namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core implementation of <see cref="IBacklogItemStore"/>.
/// </summary>
public sealed class EfBacklogItemStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IBacklogItemStore
{
    public async Task<IReadOnlyList<BacklogItem>> ListAsync(
        Guid backlogId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var items = await db.Set<BacklogItem>()
            .Where(i => i.BacklogId == backlogId)
            .ToListAsync(cancellationToken);
        return [.. items.OrderBy(i => i.Wave ?? int.MaxValue).ThenBy(i => i.Rank ?? int.MaxValue).ThenBy(i => i.CreatedAt)];
    }

    public async Task<IReadOnlyDictionary<(Guid BacklogId, BacklogItemState State), int>> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Set<BacklogItem>().GroupBy(i => new { i.BacklogId, i.State }).Select(g => new { g.Key.BacklogId, g.Key.State, Count = g.Count() }).ToListAsync(cancellationToken))
            .ToDictionary(c => (c.BacklogId, c.State), c => c.Count);
    }

    public async Task<BacklogItem?> GetAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BacklogItem>().FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);
    }

    public async Task<BacklogItem?> FindAsync(
        Guid backlogId, string externalId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BacklogItem>()
            .FirstOrDefaultAsync(i => i.BacklogId == backlogId && i.ExternalId == externalId, cancellationToken);
    }

    public async Task AddAsync(BacklogItem item, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Set<BacklogItem>().Add(item);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SavePhaseAsync(BacklogItem item, IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<BacklogItem>().FirstOrDefaultAsync(i => i.Id == item.Id, cancellationToken) is { } tracked)
        {
            (tracked.Phase, tracked.PhaseSince, tracked.PhaseSeen, tracked.PhaseNote) = (item.Phase, item.PhaseSince, item.PhaseSeen, item.PhaseNote);
            db.AddRange(changes);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task UpdateAsync(BacklogItem item, IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<BacklogItem>().FirstOrDefaultAsync(i => i.Id == item.Id, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Backlog item '{item.Id}' does not exist.");
        }

        tracked.Title = item.Title;
        tracked.Description = item.Description;
        tracked.ItemTypeName = item.ItemTypeName;
        tracked.State = item.State;
        tracked.Labels = [.. item.Labels];
        tracked.Rank = item.Rank;
        tracked.Wave = item.Wave;
        tracked.DependsOn = [.. item.DependsOn];
        tracked.ParentId = item.ParentId;
        tracked.LinkKeys = [.. item.LinkKeys];
        tracked.WorkedBy = item.WorkedBy;
        tracked.AssignedTo = item.AssignedTo;
        tracked.WorkflowId = item.WorkflowId;
        db.AddRange(changes);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<BacklogItem>().FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        db.Set<BacklogItem>().Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
