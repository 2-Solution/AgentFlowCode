namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Domain;

/// <summary>
/// Reads the items of a backlog from its configured source (Jira, GitHub,
/// GitLab, Azure DevOps or the local store). Implementations are selected per backlog
/// source type by <see cref="IBacklogSourceFactory"/>; the workflows stay
/// source-agnostic (ADR 0011).
/// </summary>
public interface IBacklogSource
{
    /// <summary>The items of the backlog in its source.</summary>
    Task<BacklogItemsResult> GetItemsAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default);
}

/// <summary>Outcome of reading a backlog: items plus the connection state.</summary>
public sealed record BacklogItemsResult(bool Connected, string State, IReadOnlyList<BacklogItem> Items)
{
    /// <summary>True when these are all open items, so a missing one is closed at the source.</summary>
    public bool IsComplete { get; init; }
}
