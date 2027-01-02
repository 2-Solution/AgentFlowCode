namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfToolUseStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IToolUseStore
{
    public async Task AddAsync(ToolUse use, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Add(use);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ToolUse>> ListAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ToolUse>().AsNoTracking().Where(u => u.RunId == runId).OrderBy(u => u.At).ToListAsync(cancellationToken);
    }
}
