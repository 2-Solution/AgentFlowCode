namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Domain;

/// <summary>Changes tickets at their source (ADR 0045). Only <see cref="BacklogDesk"/> uses it, never an agent.</summary>
public interface ITracker
{
    Task CommentAsync(string externalId, string text, CancellationToken cancellationToken);

    Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken);

    Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken);

    /// <summary>Puts the tickets into this order.</summary>
    /// <returns>False when the tracker has no order.</returns>
    Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken);
}

public interface ITrackers
{
    /// <summary>The tracker of a backlog; throws when it is not set up.</summary>
    ITracker For(ProjectBacklog backlog);
}

/// <summary>Proposals of triages and the record of every change.</summary>
public interface IBacklogPlanStore
{
    Task<BacklogProposal?> GetProposalAsync(Guid runId, CancellationToken cancellationToken = default);

    Task SaveProposalAsync(BacklogProposal proposal, CancellationToken cancellationToken = default);

    Task AddChangesAsync(IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BacklogChange>> ListChangesAsync(Guid backlogId, CancellationToken cancellationToken = default);
}
