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

    Task AddAsync(BacklogItem item, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid itemId, CancellationToken cancellationToken = default);
}
