namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentFlowCode.Domain;

/// <summary>
/// Read-only Azure DevOps backlog source (ADR 0012 + the ADR 0016 pattern,
/// decided in ADR 0019): lists the OPEN backlog work items of an Azure
/// Boards project through the Azure DevOps REST API (WiQL query + work
/// items batch) — for Azure DevOps Services (cloud: no base URL, project
/// key "org/project" or "org/project/team") and for Azure DevOps Server
/// (self-hosted: base URL set, project key "project" or "project/team").
/// Nothing is ever written: the connector only issues the read-only
/// POST .../_apis/wit/wiql and GET .../_apis/wit/workitems requests — no
/// work item update call exists anywhere in this codebase. The token is
/// only referenced by environment-variable name (ADR 0012); a missing
/// token works against the cloud only when the project is public, while an
/// Azure DevOps Server always needs a personal access token.
/// </summary>
public sealed class AzureDevOpsBacklogSource(IHttpClientFactory httpClientFactory) : IBacklogSource
{
    public const string HttpClientName = "AzureDevOpsBacklog";

    /// <summary>Base URL used for Azure DevOps Services when the backlog has none.</summary>
    public const string CloudApiBase = "https://dev.azure.com/";

    /// <summary>Pinned REST API version (7.x); Azure DevOps Server 2022 understands up to 7.x.</summary>
    public const string ApiVersion = "7.1";

    /// <summary>
    /// Read-only WIQL: the open work items of the current project (the
    /// request URL is project-scoped, so @project resolves to it) in the
    /// backlog-relevant type categories, excluding the closed states of the
    /// Agile ("Closed"), Scrum ("Done") and inherited ("Removed") processes,
    /// ordered by id. Custom process states may need wiring tuning; the
    /// query stays a snapshot read either way.
    /// </summary>
    internal const string OpenWorkItemsQuery =
        "SELECT [System.Id] FROM WorkItems "
        + "WHERE ( [System.TeamProject] = @project "
        + "AND [System.State] NOT IN ('Closed', 'Done', 'Removed') "
        + "AND ( [System.WorkItemType] IN GROUP 'Microsoft.RequirementCategory' "
        + "OR [System.WorkItemType] IN GROUP 'Microsoft.BugCategory' "
        + "OR [System.WorkItemType] IN GROUP 'Microsoft.FeatureCategory' "
        + "OR [System.WorkItemType] IN GROUP 'Microsoft.EpicCategory' ) ) "
        + "ORDER BY [System.Id]";

    public async Task<BacklogItemsResult> GetItemsAsync(
        ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        // BaseUrl non-empty => Server mode; otherwise cloud mode.
        var isServerMode = !string.IsNullOrWhiteSpace(backlog.BaseUrl);
        var parsed = isServerMode
            ? TryParseServerAddress(backlog.BaseUrl, backlog.ProjectKey)
            : TryParseCloudKey(backlog.ProjectKey);
        if (parsed is not { } address)
        {
            return new BacklogItemsResult(false, "misconfigured", []);
        }

        var http = httpClientFactory.CreateClient(HttpClientName);
        var token = ResolveToken(backlog.TokenEnvVar);

        var wiqlRequest = new HttpRequestMessage(
            HttpMethod.Post, address.RequestUrl($"_apis/wit/wiql?api-version={ApiVersion}"))
        {
            Content = JsonContent.Create(new { query = OpenWorkItemsQuery }),
        };
        var wiqlResult = await this.SendAsync<AzureDevOpsWiqlResult>(http, wiqlRequest, token, cancellationToken);
        if (!wiqlResult.IsSuccess(out var wiql, out var wiqlState))
        {
            // A 404/400 from the WiQL endpoint means the project does not
            // exist (or the api-version is too new for an older Server) —
            // report the "not connected" state like the other connectors.
            return new BacklogItemsResult(false, wiqlState, []);
        }

        var ids = wiql?.WorkItems?.Select(workItem => workItem.Id).Where(id => id > 0).ToList() ?? [];
        if (ids.Count == 0)
        {
            return new BacklogItemsResult(true, "connected", []);
        }

        var queryRequest = new HttpRequestMessage(HttpMethod.Get, address.RequestUrl(
            "_apis/wit/workitems"
            + $"?ids={string.Join(',', ids)}"
            + "&fields=System.Id,System.Title,System.State,System.WorkItemType,System.Description"
            + $"&api-version={ApiVersion}"));
        var queryResult = await this.SendAsync<AzureDevOpsWorkItemsResult>(http, queryRequest, token, cancellationToken);
        if (!queryResult.IsSuccess(out var batch, out var queryState))
        {
            return new BacklogItemsResult(false, queryState, []);
        }

        var items = (batch?.Value ?? []).Select(workItem => new BacklogItem
        {
            BacklogId = backlog.Id,
            // Azure Boards convention: "AB#<id>" (the work item link format).
            ExternalId = $"AB#{workItem.Id}",
            // The wiring keys on item types (ADR 0013); the work item type
            // maps onto that vocabulary (ADR 0019).
            ItemTypeName = MapItemTypeName(workItem.Fields?.WorkItemType),
            Title = workItem.Fields?.Title ?? string.Empty,
            Description = workItem.Fields?.Description,
            // Internal state vocabulary (ADR 0023), mapped in one place.
            State = BacklogItemStateMapping.FromAzureDevOps(workItem.Fields?.State),
        }).ToList();
        return new BacklogItemsResult(true, "connected", items);
    }

    /// <summary>
    /// Maps the Azure Boards work item type onto the wiring vocabulary of
    /// the backlog workflows (ADR 0013): User Story and Product Backlog Item
    /// both map to "Story", everything unknown (custom types, inherited
    /// process variants) maps to "Task" so a default-workflow wiring keeps
    /// working.
    /// </summary>
    internal static string MapItemTypeName(string? workItemType) => workItemType switch
    {
        "Bug" => "Bug",
        "User Story" => "Story",
        "Product Backlog Item" => "Story",
        "Feature" => "Feature",
        "Issue" => "Issue",
        _ => "Task",
    };

    private async Task<AzureDevOpsResponse<T>> SendAsync<T>(
        HttpClient http,
        HttpRequestMessage request,
        string? token,
        CancellationToken cancellationToken)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(token))
        {
            // PAT as Bearer token: works against Azure DevOps Services and
            // Azure DevOps Server alike (Server always needs one).
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        try
        {
            var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return AzureDevOpsResponse<T>.Failed($"http_{(int)response.StatusCode}");
            }

            var payload = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            return AzureDevOpsResponse<T>.Ok(payload);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            // Unreachable instance or a non-JSON response body (Azure DevOps
            // Services answers with an HTML error page for unknown
            // organizations): report the "not connected" state instead of
            // failing the request.
            return AzureDevOpsResponse<T>.Failed("unreachable");
        }
    }

    /// <summary>Cloud addressing: project key "org/project" or "org/project/team".</summary>
    private static Address? TryParseCloudKey(string? projectKey)
    {
        if (string.IsNullOrWhiteSpace(projectKey))
        {
            return null;
        }

        var parts = projectKey.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is < 2 or > 3 || parts.Any(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        var path = $"{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}/";
        var team = parts.Length == 3 ? $"{Uri.EscapeDataString(parts[2])}/" : string.Empty;
        return new Address(Base: null, PathPrefix: path + team);
    }

    /// <summary>
    /// Server addressing: the base URL must be an absolute http(s) URL; the
    /// project key is "project" or "project/team".
    /// </summary>
    private static Address? TryParseServerAddress(string? baseUrl, string? projectKey)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(projectKey))
        {
            return null;
        }

        var parts = projectKey.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 2 || parts.Any(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        var path = $"{Uri.EscapeDataString(parts[0])}/";
        var team = parts.Length == 2 ? $"{Uri.EscapeDataString(parts[1])}/" : string.Empty;
        var baseUri = new Uri(uri.GetLeftPart(UriPartial.Path).EndsWith('/')
            ? uri.GetLeftPart(UriPartial.Path)
            : uri.GetLeftPart(UriPartial.Path) + "/");
        return new Address(baseUri, path + team);
    }

    private static string? ResolveToken(string? tokenEnvVar) =>
        string.IsNullOrWhiteSpace(tokenEnvVar)
            ? null
            : Environment.GetEnvironmentVariable(tokenEnvVar);

    /// <summary>
    /// Resolves a relative API path against the Server base URL, or against
    /// the configured (cloud) HttpClient base address when no Server URL is
    /// set.
    /// </summary>
    private sealed record Address(Uri? Base, string PathPrefix)
    {
        public string? RequestUrl(string relativePath) => this.Base is null
            ? this.PathPrefix + relativePath
            : new Uri(this.Base, this.PathPrefix + relativePath).ToString();
    }

    private sealed class AzureDevOpsResponse<T>(T? payload, string? failureState)
    {
        public T? Payload { get; } = payload;

        public string? FailureState { get; } = failureState;

        public bool IsSuccess(out T? payload, out string state)
        {
            payload = this.Payload;
            state = this.FailureState ?? "connected";
            return this.FailureState is null;
        }

        public static AzureDevOpsResponse<T> Ok(T? payload) => new(payload, null);

        public static AzureDevOpsResponse<T> Failed(string state) => new(default, state);
    }

    private sealed class AzureDevOpsWiqlResult
    {
        [JsonPropertyName("workItems")]
        public List<AzureDevOpsWorkItemRef>? WorkItems { get; set; }
    }

    private sealed class AzureDevOpsWorkItemRef
    {
        public int Id { get; set; }
    }

    private sealed class AzureDevOpsWorkItemsResult
    {
        public List<AzureDevOpsWorkItem>? Value { get; set; }
    }

    private sealed class AzureDevOpsWorkItem
    {
        public int Id { get; set; }

        [JsonPropertyName("fields")]
        public AzureDevOpsWorkItemFields? Fields { get; set; }
    }

    private sealed class AzureDevOpsWorkItemFields
    {
        [JsonPropertyName("System.Title")]
        public string? Title { get; set; }

        [JsonPropertyName("System.State")]
        public string? State { get; set; }

        [JsonPropertyName("System.WorkItemType")]
        public string? WorkItemType { get; set; }

        [JsonPropertyName("System.Description")]
        public string? Description { get; set; }
    }
}