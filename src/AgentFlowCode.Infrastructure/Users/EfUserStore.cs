namespace AgentFlowCode.Infrastructure.Users;

using AgentFlowCode.Application.Users;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public sealed class EfUserStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IUserStore
{
    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync(cancellationToken);
    }

    public async Task<User?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public async Task<User?> FindAsync(string source, string subject, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Source == source && u.Subject == subject, cancellationToken);
    }

    public async Task AddAsync(User user, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(User user, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Users.Update(user);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AddSessionAsync(UserSession session, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<User?> FindBySessionAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var session = await db.UserSessions.AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == tokenHash, cancellationToken);
        return session is null || session.ExpiresAt <= now
            ? null
            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == session.UserId && !u.IsDisabled, cancellationToken);
    }

    public async Task RemoveSessionAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.UserSessions.Where(s => s.TokenHash == tokenHash).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task RemoveSessionsAsync(Guid userId, string? exceptTokenHash = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.UserSessions.Where(s => s.UserId == userId && s.TokenHash != exceptTokenHash).ExecuteDeleteAsync(cancellationToken);
        await db.Set<AccessKey>().Where(k => k.UserId == userId).ExecuteDeleteAsync(cancellationToken); // Programs are out as well.
    }
}
