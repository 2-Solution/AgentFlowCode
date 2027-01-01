namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Domain;

/// <summary>
/// Persistence port for backlog items (local backlogs store their items in
/// the database; remote sources are mirrored here once their connectors are
/// implemented).
/// </summary>
public interface IBacklogItemStore
{
    Task<IReadOnlyList<BacklogItem>> ListAsync(Guid backlogId, CancellationToken cancellationToken = default);

    Task<BacklogItem?> GetAsync(Guid itemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a mirrored item by its source identity (backlog + external id,
    /// ADR 0023). Items without an external id (local items) never match —
    /// their identity is the database row itself.
    /// </summary>
    Task<BacklogItem?> FindAsync(Guid backlogId, string externalId, CancellationToken cancellationToken = default);

    Task AddAsync(BacklogItem item, CancellationToken cancellationToken = default);

    Task UpdateAsync(BacklogItem item, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid itemId, CancellationToken cancellationToken = default);
}
