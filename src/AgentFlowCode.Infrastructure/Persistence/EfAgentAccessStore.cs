namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfAgentAccessStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IAgentAccessStore
{
    public async Task<IReadOnlyList<(AgentAccess Access, InferenceSystem? Endpoint)>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var all = await db.Set<AgentAccess>().AsNoTracking().ToListAsync(cancellationToken);
        var endpoints = await db.InferenceSystems.AsNoTracking().ToListAsync(cancellationToken);
        return [.. all.Select(a => (a, endpoints.FirstOrDefault(e => e.Id == a.InferenceSystemId)))];
    }

    public async Task SaveAsync(AgentAccess access, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Entry(access).State = await db.Set<AgentAccess>().AnyAsync(a => a.Harness == access.Harness, cancellationToken) ? EntityState.Modified : EntityState.Added;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(string harness, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<AgentAccess>().Where(a => a.Harness == harness).ExecuteDeleteAsync(cancellationToken) > 0;
    }
}
