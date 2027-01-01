namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Assistant;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfConversationStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IConversationStore
{
    public async Task<IReadOnlyList<ConversationMessage>> ListMessagesAsync(Guid userId, int newest, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var messages = await db.Set<ConversationMessage>().AsNoTracking().Where(m => m.UserId == userId)
            .OrderByDescending(m => m.Id).Take(newest).ToListAsync(cancellationToken);
        messages.Reverse();
        return messages;
    }

    public async Task<IReadOnlyList<Suggestion>> ListSuggestionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Suggestion>().AsNoTracking().Where(s => s.UserId == userId).ToListAsync(cancellationToken);
    }

    public async Task AddAsync(ConversationMessage message, IReadOnlyList<Suggestion> suggestions, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Add(message);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var suggestion in suggestions)
        {
            suggestion.MessageId = message.Id;
            db.Add(suggestion);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> ChangeStateAsync(
        Guid userId, Guid id, SuggestionState from, SuggestionState to, string? problem = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Suggestion>().Where(s => s.Id == id && s.UserId == userId && s.State == from)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.State, to).SetProperty(e => e.Problem, problem), cancellationToken) > 0;
    }

    public async Task ClearAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Set<Suggestion>().Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Set<ConversationMessage>().Where(m => m.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }
}

public sealed class EfAccessKeyStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IAccessKeyStore
{
    public async Task<IReadOnlyList<AccessKey>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<AccessKey>().AsNoTracking().Where(k => k.UserId == userId).OrderBy(k => k.Name).ToListAsync(cancellationToken);
    }

    public async Task AddAsync(AccessKey key, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Add(key);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> RemoveAsync(Guid userId, Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<AccessKey>().Where(k => k.Id == id && k.UserId == userId).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task<(AccessKey Key, User User)?> FindAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var key = await db.Set<AccessKey>().AsNoTracking().FirstOrDefaultAsync(k => k.TokenHash == tokenHash, cancellationToken);
        if (key is null || key.ExpiresAt <= now
            || await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == key.UserId && !u.IsDisabled, cancellationToken) is not { } user)
        {
            return null;
        }

        if (key.LastUsedAt is null || now - key.LastUsedAt > TimeSpan.FromMinutes(5))
        {
            await db.Set<AccessKey>().Where(k => k.Id == key.Id).ExecuteUpdateAsync(k => k.SetProperty(e => e.LastUsedAt, now), cancellationToken);
        }

        return (key, user);
    }
}
