namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Hints;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfHelpStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IHelpStore
{
    public async Task<IReadOnlyList<HelpRule>> ListRulesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        Task<List<HelpRule>> ReadAsync() => db.Set<HelpRule>().AsNoTracking().Where(r => r.UserId == userId).OrderBy(r => r.Order).ToListAsync(cancellationToken);
        if (await db.Set<HelpLook>().AnyAsync(l => l.UserId == userId, cancellationToken))
        {
            return await ReadAsync();
        }

        // The first time. Who removes all of them has a look already, and gets none back.
        db.Add(new HelpLook { UserId = userId });
        db.AddRange(HelpRules.First.Select((r, i) => new HelpRule { UserId = userId, Key = r.Key, Text = r.Text, Order = i }));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear(); // Another page was first.
        }

        return await ReadAsync();
    }

    public async Task SaveRuleAsync(HelpRule rule, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<HelpRule>().FirstOrDefaultAsync(r => r.Id == rule.Id && r.UserId == rule.UserId, cancellationToken) is { } tracked)
        {
            (tracked.Text, tracked.Before, tracked.IsOn) = (rule.Text, rule.Before, rule.IsOn);
        }
        else
        {
            db.Add(rule);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteRuleAsync(Guid userId, Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<HelpRule>().Where(r => r.Id == id && r.UserId == userId).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<Hint>> ListHintsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await db.Set<Hint>().AsNoTracking().Where(h => h.UserId == userId).ToListAsync(cancellationToken)).OrderBy(h => h.CreatedAt)];
    }

    public async Task AddHintsAsync(IReadOnlyList<Hint> hints, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.AddRange(hints);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> ChangeHintAsync(Guid userId, Guid id, HintState from, HintState to, string? problem = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        DateTimeOffset? now = DateTimeOffset.UtcNow;
        return await db.Set<Hint>().Where(h => h.Id == id && h.UserId == userId && h.State == from)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.State, to).SetProperty(h => h.Problem, problem).SetProperty(h => h.DecidedAt, now), cancellationToken) > 0;
    }

    public async Task<HelpLook> GetLookAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<HelpLook>().AsNoTracking().FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken) ?? new HelpLook { UserId = userId };
    }

    public async Task SaveLookAsync(HelpLook look, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<HelpLook>().FirstOrDefaultAsync(l => l.UserId == look.UserId, cancellationToken) is { } tracked)
        {
            (tracked.IsOn, tracked.At, tracked.Model, tracked.Seen, tracked.Problem) = (look.IsOn, look.At, look.Model, look.Seen, look.Problem);
        }
        else
        {
            db.Add(look);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class EfFactStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IFactStore
{
    public async Task<IReadOnlyList<KnownFact>> ListAsync(Guid? userId, Guid? projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await db.Set<KnownFact>().AsNoTracking().Where(f => (userId != null && f.UserId == userId) || (projectId != null && f.ProjectId == projectId)).ToListAsync(cancellationToken)).OrderBy(f => f.SavedAt)];
    }

    public async Task<KnownFact?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<KnownFact>().AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
    }

    public async Task SaveAsync(KnownFact fact, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Set<KnownFact>().FirstOrDefaultAsync(f => f.Id == fact.Id, cancellationToken) is { } tracked)
        {
            (tracked.Text, tracked.Source, tracked.SavedBy, tracked.SavedAt) = (fact.Text, fact.Source, fact.SavedBy, fact.SavedAt);
        }
        else
        {
            db.Add(fact);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<KnownFact>().Where(f => f.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }
}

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
            mark.Days += mark.LastReached?.UtcDateTime.Date == at.UtcDateTime.Date ? 0 : 1;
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
