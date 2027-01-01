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
public sealed record BacklogItemsResult(bool Connected, string State, IReadOnlyList<BacklogItem> Items);

/// <summary>
/// Thrown by the connector stubs that are not implemented yet; the API maps
/// it to the "not connected yet" state instead of an error.
/// </summary>
public sealed class ConnectorNotConnectedException(string message) : Exception(message);
