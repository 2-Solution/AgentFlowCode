namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Processes;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfProcessStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IProcessStore
{
    public async Task<IReadOnlyList<ProcessRecord>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ProcessRecord>().AsNoTracking().OrderBy(p => p.Title).ToListAsync(cancellationToken);
    }

    public async Task<ProcessRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ProcessRecord>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    public async Task<bool> SaveAsync(ProcessRecord process, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (process.Revision == 1)
        {
            db.Add(process);
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }

        return await db.Set<ProcessRecord>().Where(p => p.Id == process.Id && p.Revision == process.Revision - 1).ExecuteUpdateAsync(
            s => s.SetProperty(p => p.Title, process.Title).SetProperty(p => p.Yaml, process.Yaml).SetProperty(p => p.ProjectId, process.ProjectId)
                .SetProperty(p => p.Revision, process.Revision).SetProperty(p => p.UpdatedAt, process.UpdatedAt).SetProperty(p => p.UpdatedBy, process.UpdatedBy),
            cancellationToken) == 1;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return !await db.Set<ProjectBacklog>().AnyAsync(b => b.ProcessId == id, cancellationToken)
            && await db.Set<ProcessRecord>().Where(p => p.Id == id).ExecuteDeleteAsync(cancellationToken) == 1;
    }
}
