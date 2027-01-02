namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Processes;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfRecurringStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IRecurringStore
{
    public async Task<IReadOnlyList<RecurringWork>> ListAsync(Guid? projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<RecurringWork>().AsNoTracking().Include(w => w.Turns).Where(w => projectId == null || w.ProjectId == projectId).OrderBy(w => w.Title).ToListAsync(cancellationToken);
    }

    public async Task SaveAsync(RecurringWork work, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<RecurringWork>().FirstOrDefaultAsync(w => w.Id == work.Id, cancellationToken) is not { } tracked)
        {
            db.Add(work);
        }
        else
        {
            if ((tracked.On, tracked.Cron, tracked.Zone, tracked.IsOn) != (work.On, work.Cron, work.Zone, work.IsOn))
            {
                tracked.Mark = null; // Another trigger learns anew how things stand.
            }

            (tracked.Title, tracked.Description, tracked.BacklogId, tracked.WorkflowId, tracked.RepositoryIds) = (work.Title, work.Description, work.BacklogId, work.WorkflowId, [.. work.RepositoryIds]);
            (tracked.On, tracked.Cron, tracked.Zone, tracked.CheckStep, tracked.CheckWith, tracked.IsOn, tracked.UpdatedAt, tracked.UpdatedBy) =
                (work.On, work.Cron, work.Zone, work.CheckStep, new(work.CheckWith), work.IsOn, work.UpdatedAt, work.UpdatedBy);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveMarkAsync(Guid workId, string? mark, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Set<RecurringWork>().Where(w => w.Id == workId).ExecuteUpdateAsync(s => s.SetProperty(w => w.Mark, mark), cancellationToken);
    }

    public async Task SaveTurnAsync(RecurringTurn turn, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<RecurringTurn>().FirstOrDefaultAsync(t => t.WorkId == turn.WorkId && t.RepositoryId == turn.RepositoryId, cancellationToken) is { } tracked)
        {
            (tracked.IsDue, tracked.At, tracked.Note, tracked.ItemId) = (turn.IsDue, turn.At, turn.Note, turn.ItemId);
        }
        else
        {
            db.Add(turn);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid projectId, Guid workId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<RecurringWork>().Where(w => w.Id == workId && w.ProjectId == projectId).ExecuteDeleteAsync(cancellationToken) == 1;
    }
}
