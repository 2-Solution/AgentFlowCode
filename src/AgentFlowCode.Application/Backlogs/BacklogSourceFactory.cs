namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http;
using AgentFlowCode.Domain;

/// <summary>Selects the <see cref="IBacklogSource"/> for a backlog source type.</summary>
public interface IBacklogSourceFactory
{
    IBacklogSource Create(BacklogSourceType sourceType);
}

/// <summary>Local backlogs come from the database, the others from their tracker (ADR 0016, 0019, 0045).</summary>
public sealed class BacklogSourceFactory(
    IBacklogItemStore itemStore,
    IHttpClientFactory httpClientFactory) : IBacklogSourceFactory
{
    private readonly LocalBacklogSource local = new(itemStore);
    private readonly GithubBacklogSource github = new(httpClientFactory);
    private readonly AzureDevOpsBacklogSource azureDevOps = new(httpClientFactory);
    private readonly GitLabBacklogSource gitLab = new(httpClientFactory);
    private readonly JiraBacklogSource jira = new(httpClientFactory);

    public IBacklogSource Create(BacklogSourceType sourceType) => sourceType switch
    {
        BacklogSourceType.Local => this.local,
        BacklogSourceType.GitHub => this.github,
        BacklogSourceType.AzureDevOps => this.azureDevOps,
        BacklogSourceType.GitLab => this.gitLab,
        BacklogSourceType.Jira => this.jira,
        _ => throw new ArgumentOutOfRangeException(nameof(sourceType), sourceType, null),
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
