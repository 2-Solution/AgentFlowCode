namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stages;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfStageStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IStageStore
{
    public async Task<IReadOnlyList<ProjectStage>> ListAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ProjectStage>().AsNoTracking().Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.Order).ThenBy(s => s.Name).ToListAsync(cancellationToken);
    }

    public async Task AddAsync(ProjectStage stage, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Add(stage);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(ProjectStage stage, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (!await db.Set<ProjectStage>().AnyAsync(s => s.Id == stage.Id && s.ProjectId == stage.ProjectId, cancellationToken))
        {
            return false;
        }

        db.Update(stage);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid projectId, Guid stageId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ProjectStage>().Where(s => s.Id == stageId && s.ProjectId == projectId).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task AddRecordAsync(StageRecord entry, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<StageRecord>> ListRecordsAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var records = await db.Set<StageRecord>().AsNoTracking()
            .Where(r => db.Set<ProjectStage>().Any(s => s.Id == r.StageId && s.ProjectId == projectId)).ToListAsync(cancellationToken);
        return [.. records.OrderByDescending(r => r.At)]; // SQLite cannot sort by a time with offset.
    }
}
