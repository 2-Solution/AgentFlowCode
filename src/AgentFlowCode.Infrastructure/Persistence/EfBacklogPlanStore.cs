namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfBacklogPlanStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IBacklogPlanStore
{
    public async Task<BacklogProposal?> GetProposalAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BacklogProposal>().AsNoTracking().FirstOrDefaultAsync(p => p.RunId == runId, cancellationToken);
    }

    public async Task SaveProposalAsync(BacklogProposal proposal, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var isKnown = await db.Set<BacklogProposal>().AnyAsync(p => p.Id == proposal.Id, cancellationToken);
        db.Entry(proposal).State = isKnown ? EntityState.Modified : EntityState.Added;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AddChangesAsync(IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default)
    {
        if (changes.Count == 0)
        {
            return;
        }

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.AddRange(changes);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BacklogChange>> ListChangesAsync(Guid backlogId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var changes = db.Set<BacklogChange>().AsNoTracking().Where(c => c.BacklogId == backlogId);

        // SQLite cannot sort by a time with an offset.
        return db.Database.IsSqlite()
            ? [.. (await changes.ToListAsync(cancellationToken)).OrderByDescending(c => c.At).Take(200)]
            : await changes.OrderByDescending(c => c.At).Take(200).ToListAsync(cancellationToken);
    }
}
