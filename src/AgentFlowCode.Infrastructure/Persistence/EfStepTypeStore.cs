namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfStepTypeStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IStepTypeStore
{
    public async Task<IReadOnlyList<StepTypeVersion>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<StepTypeVersion>().AsNoTracking().OrderBy(v => v.Key).ThenByDescending(v => v.Number).ToListAsync(cancellationToken);
    }

    public async Task<bool> AddAsync(StepTypeVersion version, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Add(version);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.Set<StepTypeVersion>().AnyAsync(v => v.Key == version.Key && v.Number == version.Number, cancellationToken))
            {
                return false;
            }

            throw;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Set<StepTypeVersion>().Where(v => v.Key == key).ExecuteDeleteAsync(cancellationToken);
    }
}
