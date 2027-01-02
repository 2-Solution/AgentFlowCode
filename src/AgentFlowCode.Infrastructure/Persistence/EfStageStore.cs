namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Devices;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfStageStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IStageStore
{
    public async Task<IReadOnlyList<ProjectStage>> ListAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await WithDevicesAsync(db, await db.Set<ProjectStage>().AsNoTracking().Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.Order).ThenBy(s => s.Name).ToListAsync(cancellationToken), cancellationToken);
    }

    /// <summary>Kept are paths, given out are whole addresses: when the device moves, the stages move with it (ADR 0070).</summary>
    internal static async Task<List<ProjectStage>> WithDevicesAsync(AgentFlowDbContext db, List<ProjectStage> stages, CancellationToken cancellationToken)
    {
        if (stages.Exists(s => s.DeviceId is not null))
        {
            var addresses = await db.Set<Device>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Address, cancellationToken);
            foreach (var stage in stages.Where(s => s.DeviceId is not null))
            {
                var device = addresses.GetValueOrDefault(stage.DeviceId!.Value);
                stage.Address = DeviceAddress.On(device, stage.Address);
                stage.HealthAddress = stage.HealthAddress is null ? null : DeviceAddress.On(device, stage.HealthAddress);
                stage.VersionAddress = stage.VersionAddress is null ? null : DeviceAddress.On(device, stage.VersionAddress);
            }
        }

        return stages;
    }

    private static async Task<ProjectStage> WithoutDeviceAsync(AgentFlowDbContext db, ProjectStage stage, CancellationToken cancellationToken)
    {
        if (stage.DeviceId is not { } id)
        {
            return stage;
        }

        var device = (await db.Set<Device>().AsNoTracking().FirstAsync(d => d.Id == id, cancellationToken)).Address;
        var kept = (ProjectStage)db.Entry(stage).CurrentValues.ToObject();
        (kept.Address, kept.HealthAddress, kept.VersionAddress) =
            (DeviceAddress.Without(device, stage.Address), DeviceAddress.Without(device, stage.HealthAddress), DeviceAddress.Without(device, stage.VersionAddress));
        return kept;
    }

    public async Task AddAsync(ProjectStage stage, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Add(await WithoutDeviceAsync(db, stage, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(ProjectStage stage, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (!await db.Set<ProjectStage>().AnyAsync(s => s.Id == stage.Id && s.ProjectId == stage.ProjectId, cancellationToken))
        {
            return false;
        }

        db.Update(await WithoutDeviceAsync(db, stage, cancellationToken));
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
            .Where(r => db.Set<ProjectStage>().Any(s => s.Id == r.StageId && s.ProjectId == projectId))
            .Select(r => new StageRecord
            {
                Id = r.Id, StageId = r.StageId, RunId = r.RunId, TaskId = r.TaskId, TaskTitle = r.TaskTitle, Action = r.Action, Commit = r.Commit, Succeeded = r.Succeeded,
                // Read again every few seconds; the whole output stands in the run.
                Details = r.Details == null ? null : r.Details.Substring(0, r.Details.Length < 300 ? r.Details.Length : 300), ApprovedBy = r.ApprovedBy, At = r.At,
            }).ToListAsync(cancellationToken);
        return [.. records.OrderByDescending(r => r.At)]; // SQLite cannot sort by a time with offset.
    }
}
