namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Devices;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfDeviceStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IDeviceStore
{
    public async Task<IReadOnlyList<Device>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Device>().AsNoTracking().OrderBy(d => d.Name).ToListAsync(cancellationToken);
    }

    public async Task SaveAsync(Device device, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<Device>().FirstOrDefaultAsync(d => d.Id == device.Id, cancellationToken) is { } tracked)
        {
            (tracked.Name, tracked.Kind, tracked.Address, tracked.Access, tracked.ConnectedWith, tracked.SavedBy) =
                (device.Name, device.Kind, device.Address, device.Access, [.. device.ConnectedWith], device.SavedBy);
        }
        else
        {
            db.Add(device);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        foreach (var other in (await db.Set<Device>().ToListAsync(cancellationToken)).Where(d => d.ConnectedWith.Contains(id)))
        {
            other.ConnectedWith = [.. other.ConnectedWith.Where(d => d != id)];
        }

        await db.SaveChangesAsync(cancellationToken);
        return await db.Set<Device>().Where(d => d.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyDictionary<string, ReachMark>> ListMarksAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ReachMark>().AsNoTracking().ToDictionaryAsync(m => m.Key, cancellationToken);
    }

    public async Task MarkAsync(string key, bool isReached, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<ReachMark>().FirstOrDefaultAsync(m => m.Key == key, cancellationToken) is not { } mark)
        {
            db.Add(mark = new ReachMark { Key = key });
        }

        if (!isReached)
        {
            mark.MissingSince ??= at;
        }
        else
        {
            (mark.LastReached, mark.MissingSince) = (at, null);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task KeepMarksAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var gone = (await db.Set<ReachMark>().Select(m => m.Key).ToListAsync(cancellationToken)).Except(keys).ToList();
        await db.Set<ReachMark>().Where(m => gone.Contains(m.Key)).ExecuteDeleteAsync(cancellationToken);
    }
}
