namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stages;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfStageTypeStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IStageTypeStore, IDisposable
{
    private readonly SemaphoreSlim turn = new(1, 1);

    public async Task<IReadOnlyList<StageType>> ListAsync(CancellationToken cancellationToken = default)
    {
        await this.turn.WaitAsync(cancellationToken);
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var types = await db.Set<StageType>().OrderBy(t => t.Order).ThenBy(t => t.Name).ToListAsync(cancellationToken);
            if (types.Count == 0)
            {
                types = [.. StageTypes.Usual()];
                db.AddRange(types);
            }

            foreach (var stage in await db.Set<ProjectStage>().Where(s => s.TypeId == null).ToListAsync(cancellationToken))
            {
                stage.TypeId = StageTypes.Fitting(stage, types)?.Id;
            }

            await db.SaveChangesAsync(cancellationToken);
            return types;
        }
        finally
        {
            this.turn.Release();
        }
    }

    public async Task<IReadOnlyList<ProjectStage>> ListStagesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await EfStageStore.WithDevicesAsync(db, await db.Set<ProjectStage>().AsNoTracking().OrderBy(s => s.Order).ThenBy(s => s.Name).ToListAsync(cancellationToken), cancellationToken);
    }

    public async Task SaveAsync(StageType type, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Entry(type).State = await db.Set<StageType>().AnyAsync(t => t.Id == type.Id, cancellationToken) ? EntityState.Modified : EntityState.Added;
        foreach (var stage in await db.Set<ProjectStage>().Where(s => s.TypeId == type.Id).ToListAsync(cancellationToken))
        {
            stage.Kind = type.Kind;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Set<StageType>().Where(t => t.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    public void Dispose() => this.turn.Dispose();
}
