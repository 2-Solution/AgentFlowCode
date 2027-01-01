namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http;
using AgentFlowCode.Domain;

/// <summary>Selects the <see cref="IBacklogSource"/> for a backlog source type.</summary>
public interface IBacklogSourceFactory
{
    IBacklogSource Create(BacklogSourceType sourceType);
}

/// <summary>
/// Default factory: local backlogs read from the item store; GitHub reads
/// the open issues of a repository (read-only, ADR 0016); Azure DevOps
/// reads the open work items of a project (read-only, ADR 0019); Jira and
/// GitLab are connector stubs that report "not connected yet" (ADR 0011).
/// </summary>
public sealed class BacklogSourceFactory(
    IBacklogItemStore itemStore,
    IHttpClientFactory httpClientFactory) : IBacklogSourceFactory
{
    private readonly LocalBacklogSource local = new(itemStore);
    private readonly GithubBacklogSource github = new(httpClientFactory);
    private readonly AzureDevOpsBacklogSource azureDevOps = new(httpClientFactory);
    private readonly NotConnectedBacklogSource notConnected = new();

    public IBacklogSource Create(BacklogSourceType sourceType) => sourceType switch
    {
        BacklogSourceType.Local => this.local,
        BacklogSourceType.GitHub => this.github,
        BacklogSourceType.AzureDevOps => this.azureDevOps,
        _ => this.notConnected,
    };
}

/// <summary>Reads the items of a local backlog from the database.</summary>
public sealed class LocalBacklogSource(IBacklogItemStore itemStore) : IBacklogSource
{
    public async Task<BacklogItemsResult> GetItemsAsync(
        ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        var items = await itemStore.ListAsync(backlog.Id, cancellationToken);
        return new BacklogItemsResult(true, "connected", items);
    }
}

/// <summary>Placeholder for the remote connectors (Jira, GitHub, GitLab).</summary>
public sealed class NotConnectedBacklogSource : IBacklogSource
{
    public Task<BacklogItemsResult> GetItemsAsync(
        ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        throw new ConnectorNotConnectedException(
            $"The {backlog.SourceType} backlog connector is not implemented yet; the backlog source is not connected.");
    }
}
