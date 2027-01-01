namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

public interface IConnectionStore
{
    Task<IReadOnlyList<Connection>> ListAsync(CancellationToken cancellationToken = default);

    Task<Connection?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConnectionUse>> ListUsesAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves it, and hands address and credential on to everything that uses it.</summary>
    Task SaveAsync(Connection connection, CancellationToken cancellationToken = default);

    /// <returns>False when it does not exist or is still used.</returns>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives every repository, backlog and stage that reaches outside without a
    /// connection the one that fits, or a new one for just its projects.
    /// </summary>
    Task AdoptAsync(CancellationToken cancellationToken = default);
}
