namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfResponsibilityStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IResponsibilityStore
{
    public async Task<IReadOnlyList<Responsibility>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Responsibility>().AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task SetAsync(Guid resourceId, IReadOnlyList<Responsibility> responsibilities, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var old = await db.Set<Responsibility>().Where(r => r.ResourceId == resourceId).ToListAsync(cancellationToken);
        db.RemoveRange(old.Where(o => !responsibilities.Any(r => r.Duty == o.Duty && r.UserId == o.UserId)));
        db.AddRange(responsibilities.Where(r => !old.Any(o => r.Duty == o.Duty && r.UserId == o.UserId)));
        await db.SaveChangesAsync(cancellationToken);
    }
}
