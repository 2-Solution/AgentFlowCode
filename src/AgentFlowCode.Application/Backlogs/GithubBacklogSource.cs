namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentFlowCode.Domain;

/// <summary>
/// Read-only GitHub backlog source (ADR 0012 + ADR 0016): lists the OPEN
/// issues of the configured repository ("owner/repo") through the GitHub
/// REST API. Nothing is ever written to the repository. The token is only
/// referenced by environment-variable name (ADR 0012); a missing token is
/// fine for public repositories.
/// </summary>
public sealed class GithubBacklogSource(IHttpClientFactory httpClientFactory) : IBacklogSource
{
    public const string HttpClientName = "GithubBacklog";

    /// <summary>API base URL used when the backlog has no explicit base URL.</summary>
    public const string DefaultApiBase = "https://api.github.com/";

    public async Task<BacklogItemsResult> GetItemsAsync(
        ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        if (!TryParseRepository(backlog.ProjectKey, out var owner, out var repository))
        {
            return new BacklogItemsResult(false, "misconfigured", []);
        }

        var http = httpClientFactory.CreateClient(HttpClientName);
        var request = new HttpRequestMessage(HttpMethod.Get, $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/issues?state=open&per_page=100");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        var token = string.IsNullOrWhiteSpace(backlog.TokenEnvVar)
            ? null
            : Environment.GetEnvironmentVariable(backlog.TokenEnvVar);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        try
        {
            var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new BacklogItemsResult(false, $"http_{(int)response.StatusCode}", []);
            }

            var issues = await response.Content
                .ReadFromJsonAsync<List<GithubIssue>>(cancellationToken) ?? [];
            var items = issues
                .Where(issue => issue.PullRequest is null)
                .Select(issue => new BacklogItem
                {
                    BacklogId = backlog.Id,
                    ExternalId = $"#{issue.Number}",
                    // GitHub has no item types; the wiring keys on "Issue" (ADR 0013).
                    ItemTypeName = "Issue",
                    Title = issue.Title ?? string.Empty,
                    Description = issue.Body,
                    // Internal state vocabulary (ADR 0023), mapped in one place.
                    State = BacklogItemStateMapping.FromGitHub(issue.State),
                })
                .ToList();
            return new BacklogItemsResult(true, "connected", items);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            // Unreachable API: report the "not connected" state like the
            // other connectors instead of failing the request.
            return new BacklogItemsResult(false, "unreachable", []);
        }
    }

    private static bool TryParseRepository(string? projectKey, out string owner, out string repository)
    {
        owner = repository = string.Empty;
        if (string.IsNullOrWhiteSpace(projectKey))
        {
            return false;
        }

        var parts = projectKey.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace))
        {
            return false;
        }

        owner = parts[0];
        repository = parts[1];
        return true;
    }

    private sealed class GithubIssue
    {
        public int Number { get; set; }

        public string? Title { get; set; }

        public string? Body { get; set; }

        /// <summary>Issue lifecycle state ("open"/"closed"); mapped onto the internal vocabulary (ADR 0023).</summary>
        public string? State { get; set; }

        /// <summary>Present on pull requests; pull requests are not backlog items.</summary>
        [JsonPropertyName("pull_request")]
        public JsonElement? PullRequest { get; set; }
    }
}
