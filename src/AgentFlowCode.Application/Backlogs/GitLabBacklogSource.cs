namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentFlowCode.Domain;

/// <summary>Open issues of a GitLab project, on gitlab.com or an own server (ADR 0045).</summary>
public sealed class GitLabBacklogSource(IHttpClientFactory httpClientFactory) : IBacklogSource
{
    private const int PageSize = 100;
    private const int MaxPages = 20;

    public static string? ProjectUrl(ProjectBacklog backlog)
    {
        var server = string.IsNullOrWhiteSpace(backlog.BaseUrl) ? "https://gitlab.com" : backlog.BaseUrl.Trim().TrimEnd('/');
        return backlog.ProjectKey?.Trim().Trim('/') is { Length: > 0 } key && key.Contains('/')
            ? $"{server}/api/v4/projects/{Uri.EscapeDataString(key)}"
            : null;
    }

    public async Task<BacklogItemsResult> GetItemsAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        if (ProjectUrl(backlog) is not { } project)
        {
            return new BacklogItemsResult(false, "misconfigured", []);
        }

        var items = new List<BacklogItem>();
        for (var page = 1; page <= MaxPages; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{project}/issues?state=opened&per_page={PageSize}&page={page}");
            if (TrackerToken.Of(backlog) is { } token)
            {
                request.Headers.Add("PRIVATE-TOKEN", token);
            }

            var (issues, state) = await TrackerToken.ReadAsync<List<Issue>>(httpClientFactory, request, cancellationToken);
            if (issues is null)
            {
                return new BacklogItemsResult(false, state, []);
            }

            items.AddRange(issues.Select(issue => new BacklogItem
            {
                BacklogId = backlog.Id,
                ExternalId = $"#{issue.Number}",
                ItemTypeName = issue.Type == "task" ? "Task" : "Issue",
                Labels = issue.Labels ?? [],
                Title = issue.Title ?? string.Empty,
                Description = issue.Description,
                State = BacklogItemStateMapping.FromGitLab(issue.State, issue.Labels),
            }));
            if (issues.Count < PageSize)
            {
                return new BacklogItemsResult(true, "connected", items) { IsComplete = true };
            }
        }

        return new BacklogItemsResult(true, "connected", items);
    }

    private sealed class Issue
    {
        [JsonPropertyName("iid")] public int Number { get; set; }
        [JsonPropertyName("issue_type")] public string? Type { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? State { get; set; }
        public List<string>? Labels { get; set; }
    }
}

/// <summary>What the clients of the trackers share.</summary>
public static class TrackerToken
{
    public const string HttpClientName = "Trackers";

    public static string? Of(ProjectBacklog backlog) => Credentials.Read(backlog.TokenEnvVar);

    /// <summary>The server of the backlog without a slash at the end.</summary>
    public static string? Server(ProjectBacklog backlog) => string.IsNullOrWhiteSpace(backlog.BaseUrl) ? null : backlog.BaseUrl.Trim().TrimEnd('/');

    /// <summary>Each tracker wants its token in another way (ADR 0045, 0057).</summary>
    public static void Authorize(BacklogSourceType type, HttpRequestHeaders headers, string token)
    {
        static AuthenticationHeaderValue Basic(string pair) => new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(pair)));
        switch (type)
        {
            case BacklogSourceType.GitLab: headers.Add("PRIVATE-TOKEN", token); break;
            case BacklogSourceType.Redmine: headers.Add("X-Redmine-API-Key", token); break;
            case BacklogSourceType.ServiceNow when !token.Contains(':'): headers.Add("x-sn-apikey", token); break;
            case BacklogSourceType.ServiceNow: headers.Authorization = Basic(token); break;
            case BacklogSourceType.OpenProject: headers.Authorization = Basic("apikey:" + token); break;
            case BacklogSourceType.AzureDevOps: headers.Authorization = Basic(":" + token); break;
            case BacklogSourceType.Jira: headers.Authorization = JiraBacklogSource.Authorization(token); break;
            case BacklogSourceType.Linear when token.StartsWith("lin_api_", StringComparison.Ordinal): headers.TryAddWithoutValidation("Authorization", token); break;
            default: headers.Authorization = new AuthenticationHeaderValue("Bearer", token); break;
        }
    }

    /// <summary>The answer, or null and why there is none.</summary>
    internal static async Task<(T? Value, string State)> ReadAsync<T>(
        IHttpClientFactory clients, HttpRequestMessage request, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode
                ? (await response.Content.ReadFromJsonAsync<T>(cancellationToken), "connected")
                : (null, $"http_{(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
        {
            return (null, "unreachable"); // Also a sign-in page instead of data.
        }
    }
}
