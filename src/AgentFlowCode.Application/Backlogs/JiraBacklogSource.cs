namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http.Headers;
using System.Text;
using AgentFlowCode.Domain;

/// <summary>
/// Issues of a Jira project that are not done (ADR 0045). Jira Cloud and Jira
/// Data Center differ in the search and its paging; both give plain text in
/// version 2 of the API.
/// </summary>
public sealed class JiraBacklogSource(IHttpClientFactory httpClientFactory) : IBacklogSource
{
    private const int PageSize = 100;
    private const int MaxPages = 20;

    public static bool IsCloud(ProjectBacklog backlog) =>
        Uri.TryCreate(backlog.BaseUrl, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".atlassian.net", StringComparison.OrdinalIgnoreCase);

    /// <summary>Jira Cloud wants the mail address with the token ("me@example.com:token"), Data Center the token alone.</summary>
    public static AuthenticationHeaderValue Authorization(string token) => token.Contains(':')
        ? new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(token)))
        : new AuthenticationHeaderValue("Bearer", token);

    public async Task<BacklogItemsResult> GetItemsAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        var key = backlog.ProjectKey?.Trim();
        if (string.IsNullOrEmpty(key) || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') || string.IsNullOrWhiteSpace(backlog.BaseUrl))
        {
            return new BacklogItemsResult(false, "misconfigured", []);
        }

        var search = $"{backlog.BaseUrl.Trim().TrimEnd('/')}/rest/api/2/search{(IsCloud(backlog) ? "/jql" : string.Empty)}"
            + $"?jql={Uri.EscapeDataString($"project = \"{key}\" AND statusCategory != Done ORDER BY created ASC")}"
            + $"&fields=summary,description,issuetype,labels,status,parent,issuelinks&maxResults={PageSize}";
        var items = new List<BacklogItem>();
        var next = string.Empty;
        for (var page = 0; page < MaxPages; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, search + next);
            if (TrackerToken.Of(backlog) is { } token)
            {
                request.Headers.Authorization = Authorization(token);
            }

            var (found, state) = await TrackerToken.ReadAsync<Page>(httpClientFactory, request, cancellationToken);
            if (found is null)
            {
                return new BacklogItemsResult(false, state, []);
            }

            items.AddRange(found.Issues.Select(issue => new BacklogItem
            {
                BacklogId = backlog.Id,
                ExternalId = issue.Key,
                ItemTypeName = issue.Fields?.Issuetype?.Name ?? "Task",
                Labels = issue.Fields?.Labels ?? [],
                Title = issue.Fields?.Summary ?? string.Empty,
                Description = issue.Fields?.Description,
                State = BacklogItemStateMapping.FromJira(issue.Fields?.Status?.StatusCategory?.Key),
                ParentKey = issue.Fields?.Parent?.Key,
                LinkKeys = [.. (issue.Fields?.Issuelinks ?? []).Select(l => (l.InwardIssue ?? l.OutwardIssue)?.Key).OfType<string>().Distinct()],
            }));
            var isLast = IsCloud(backlog) ? string.IsNullOrEmpty(found.NextPageToken) : found.Issues.Count == 0 || items.Count >= found.Total;
            if (isLast)
            {
                return new BacklogItemsResult(true, "connected", items) { IsComplete = true };
            }

            next = IsCloud(backlog) ? $"&nextPageToken={Uri.EscapeDataString(found.NextPageToken!)}" : $"&startAt={items.Count}";
        }

        return new BacklogItemsResult(true, "connected", items);
    }

    private sealed record Page(List<Issue> Issues, string? NextPageToken, int Total);

    private sealed record Issue(string Key, Fields? Fields);

    private sealed record Fields(string? Summary, string? Description, Named? Issuetype, List<string>? Labels, Status? Status, Keyed? Parent = null, List<Link>? Issuelinks = null);

    private sealed record Keyed(string Key);

    private sealed record Link(Keyed? InwardIssue, Keyed? OutwardIssue);

    private sealed record Named(string? Name);

    private sealed record Status(Category? StatusCategory);

    private sealed record Category(string? Key);
}
