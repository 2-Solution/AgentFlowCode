namespace AgentFlowCode.Application.Users;

using AgentFlowCode.Domain;

/// <summary>Persistence port for users and their sessions (ADR 0040).</summary>
public interface IUserStore
{
    Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken = default);

    Task<User?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<User?> FindAsync(string source, string subject, CancellationToken cancellationToken = default);

    Task AddAsync(User user, CancellationToken cancellationToken = default);

    Task UpdateAsync(User user, CancellationToken cancellationToken = default);

    Task AddSessionAsync(UserSession session, CancellationToken cancellationToken = default);

    /// <summary>The user of a valid session; null when it is unknown, over, or the user is disabled.</summary>
    Task<User?> FindBySessionAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken = default);

    Task RemoveSessionAsync(string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>Signs a user out everywhere, except in the session to keep.</summary>
    Task RemoveSessionsAsync(Guid userId, string? exceptTokenHash = null, CancellationToken cancellationToken = default);
}
