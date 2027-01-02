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

    /// <summary>How many items each backlog has in each state.</summary>
    Task<IReadOnlyDictionary<(Guid BacklogId, BacklogItemState State), int>> CountAsync(CancellationToken cancellationToken = default);

    Task<BacklogItem?> GetAsync(Guid itemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a mirrored item by its source identity (backlog + external id,
    /// ADR 0023). Items without an external id (local items) never match —
    /// their identity is the database row itself.
    /// </summary>
    Task<BacklogItem?> FindAsync(Guid backlogId, string externalId, CancellationToken cancellationToken = default);

    Task AddAsync(BacklogItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the item and the record of its changes together: who sees the new
    /// state (a run that waits for it) also finds who set it.
    /// </summary>
    Task UpdateAsync(BacklogItem item, IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default);

    /// <summary>Saves only where the item stands in its process; nothing else writes that.</summary>
    Task SavePhaseAsync(BacklogItem item, IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid itemId, CancellationToken cancellationToken = default);
}
