namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Domain;

/// <summary>Reads and changes tickets at their source (ADR 0045, 0067). Agents reach it only through the tools of their step.</summary>
public interface ITracker
{
    /// <summary>The ticket as it is now, also a closed one; null when there is none that this account may see.</summary>
    Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken);

    /// <summary>The comments of people, the oldest first.</summary>
    Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken);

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

    /// <summary>Only for reading: what is public needs no token.</summary>
    ITracker ForReading(ProjectBacklog backlog) => this.For(backlog);
}

/// <summary>Proposals of triages and the record of every change.</summary>
public interface IBacklogPlanStore
{
    Task<BacklogProposal?> GetProposalAsync(Guid runId, CancellationToken cancellationToken = default);

    Task SaveProposalAsync(BacklogProposal proposal, CancellationToken cancellationToken = default);

    Task AddChangesAsync(IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BacklogChange>> ListChangesAsync(Guid backlogId, CancellationToken cancellationToken = default);
}
