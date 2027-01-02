namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Events;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfEventMarkStore(IDbContextFactory<AgentFlowDbContext> contexts) : IEventMarkStore
{
    public async Task<IReadOnlyDictionary<string, string>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.EventMarks.AsNoTracking().ToDictionaryAsync(m => m.Key, m => m.Value, cancellationToken);
    }

    public async Task SaveAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await db.EventMarks.FindAsync([key], cancellationToken) is { } mark)
        {
            mark.Value = value;
        }
        else
        {
            db.EventMarks.Add(new EventMark { Key = key, Value = value });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.EventMarks.Where(m => keys.Contains(m.Key)).ExecuteDeleteAsync(cancellationToken);
    }
}
