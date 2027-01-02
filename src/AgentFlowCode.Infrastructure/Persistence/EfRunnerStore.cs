namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfRunnerStore(IDbContextFactory<AgentFlowDbContext> contexts) : IRunnerStore
{
    public async Task<IReadOnlyList<Runner>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Runners.AsNoTracking().OrderBy(r => r.Name).ToListAsync(cancellationToken);
    }

    public async Task<Runner?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Runners.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task<Runner?> FindByKeyAsync(string keyHash, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Runners.AsNoTracking().FirstOrDefaultAsync(r => r.KeyHash == keyHash, cancellationToken);
    }

    public async Task SaveAsync(Runner runner, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        db.Entry(runner).State = await db.Runners.AnyAsync(r => r.Id == runner.Id, cancellationToken) ? EntityState.Modified : EntityState.Added;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SeenAsync(Guid id, string version, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Runners.Where(r => r.Id == id).ExecuteUpdateAsync(r => r.SetProperty(x => x.LastSeenAt, now).SetProperty(x => x.Version, version), cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Runners.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }
}
