namespace AgentFlowCode.Application.Backlogs;

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Domain;

/// <param name="Name">What a backlog takes as its key, such as owner/repository or SHOP.</param>
/// <param name="Address">Address of a repository; null for a project of a tracker.</param>
/// <param name="HasTickets">A backlog can read it.</param>
/// <param name="IsReadOnly">The account may surely not write; what the token may is not told.</param>
public sealed record ConnectionPlace(string Name, string? Title, string? Address, bool HasTickets, bool IsReadOnly = false);

/// <param name="Account">Who the token belongs to, as far as the service tells.</param>
/// <param name="IsComplete">False when the account reaches more than is listed.</param>
/// <param name="Problem">Why nothing can be listed.</param>
/// <param name="Note">What is not listed although it may be there, and the right it needs.</param>
public sealed record ConnectionContent(string? Account, IReadOnlyList<ConnectionPlace> Places, bool IsComplete = true, string? Problem = null, string? Note = null);

/// <summary>What the account of a connection reaches: repositories, and projects with tickets (ADR 0055).</summary>
public sealed class ConnectionContents(IHttpClientFactory clients)
{
    private const int MaxPages = 5;

    /// <summary>Null: this kind has nothing to list.</summary>
    public async Task<ConnectionContent?> ReadAsync(Connection connection, CancellationToken cancellationToken)
    {
        if (connection.IsServer || connection.IsChannel || connection.Kind is ConnectionKind.Webhook or ConnectionKind.Git or ConnectionKind.ServiceNow)
        {
            return null;
        }

        if (Credentials.Read(connection.CredentialEnvVar) is not { } token)
        {
            return new(null, [], Problem: "Without a token nobody is signed in there. Add one to see what it reaches.");
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(20));
        var ask = new Asker(clients.CreateClient(TrackerToken.HttpClientName), connection.Kind, token, patience.Token);
        var server = connection.Address?.TrimEnd('/');
        try
        {
            return connection.Kind switch
            {
                ConnectionKind.GitHub => await GitHubAsync(ask, connection.Address, GithubBacklogSource.ApiBase(new ProjectBacklog { BaseUrl = connection.Address })),
                ConnectionKind.GitLab => await GitLabAsync(ask, (server ?? "https://gitlab.com") + "/api/v4"),
                ConnectionKind.AzureDevOps => await AzureDevOpsAsync(ask, connection, server),
                ConnectionKind.Bitbucket when server is null || connection.Host == "bitbucket.org" => await BitbucketAsync(ask),
                ConnectionKind.Bitbucket => await BitbucketServerAsync(ask, server + "/rest/api/latest"),
                ConnectionKind.Gitea => await GiteaAsync(ask, server + "/api/v1"),
                ConnectionKind.Jira => new(Text((await ask.GetAsync(server + "/rest/api/2/myself"))?["displayName"]), Projects(await ask.GetAsync(server + "/rest/api/2/project"), "key", "name")),
                ConnectionKind.Linear => await LinearAsync(ask, (server ?? "https://api.linear.app") + "/graphql"),
                ConnectionKind.YouTrack => await YouTrackAsync(ask, server + "/api"),
                ConnectionKind.OpenProject => await OpenProjectAsync(ask, server + "/api/v3"),
                _ => await RedmineAsync(ask, server!),
            };
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new(null, [], Problem: "It did not tell what this account reaches; the token may lack the right to list it.");
        }
    }

    private static async Task<ConnectionContent> GitHubAsync(Asker ask, string? address, string api)
    {
        var account = Text((await ask.GetAsync(api + "user"))?["login"]);
        var (all, complete) = await ask.PagesAsync(page => $"{api}user/repos?sort=pushed&per_page=100&page={page}");
        var (boards, note) = await GitHubBoardsAsync(ask, GithubBoard.Api(new ProjectBacklog { BaseUrl = address }));
        return new(account, [.. all.Where(r => !Is(r["archived"])).Select(r => new ConnectionPlace(
            Text(r["full_name"])!, null, Text(r["html_url"]), Is(r["has_issues"]), !Is(r["permissions"]?["push"]))), .. boards], complete, Note: note);
    }

    /// <summary>Boards of the account and of its organizations. Without the right for one of them the others still come.</summary>
    private static async Task<(IReadOnlyList<ConnectionPlace> Boards, string? Note)> GitHubBoardsAsync(Asker ask, string api)
    {
        const string Boards = "projectsV2(first: 100) { nodes { number title closed viewerCanUpdate } }";
        var answer = (await ask.GetAsync(api, new { query = $"{{ viewer {{ login {Boards} organizations(first: 50) {{ nodes {{ login {Boards} }} }} }} }}" }, mayFail: true)) as JsonObject;
        var viewer = answer?["data"]?["viewer"];
        IEnumerable<ConnectionPlace> Of(string owners, JsonNode? owner) => List(owner?["projectsV2"]?["nodes"]).OfType<JsonObject>().Where(b => !Is(b["closed"]))
            .Select(b => new ConnectionPlace($"{owners}/{Text(owner!["login"])}/projects/{Number(b["number"])}", Text(b["title"]), null, true, !Is(b["viewerCanUpdate"])));
        return ([.. Of("users", viewer), .. List(viewer?["organizations"]?["nodes"]).SelectMany(o => Of("orgs", o))],
            answer?["errors"] is JsonArray { Count: > 0 } || viewer is null ? "Not all project boards could be listed. " + GithubBoard.NeededRight : null);
    }

    private static async Task<ConnectionContent> GitLabAsync(Asker ask, string api)
    {
        var account = Text((await ask.GetAsync(api + "/user"))?["username"]);
        var (all, complete) = await ask.PagesAsync(page => $"{api}/projects?membership=true&archived=false&order_by=last_activity_at&per_page=100&page={page}");
        return new(account, [.. all.Select(r => new ConnectionPlace(
            Text(r["path_with_namespace"])!, null, Text(r["web_url"]), Text(r["issues_access_level"]) != "disabled",
            Math.Max(Number(r["permissions"]?["project_access"]?["access_level"]), Number(r["permissions"]?["group_access"]?["access_level"])) is > 0 and < 30))], complete);
    }

    private static async Task<ConnectionContent> AzureDevOpsAsync(Asker ask, Connection connection, string? server)
    {
        if (server is null || (connection.Host == "dev.azure.com" && new Uri(server).AbsolutePath == "/"))
        {
            return new(null, [], Problem: "Azure DevOps lists by organization: enter https://dev.azure.com/organization as the address.");
        }

        var cloud = connection.Host == "dev.azure.com" ? new Uri(server).AbsolutePath.Trim('/') + "/" : string.Empty;
        var account = Text((await ask.GetAsync(server + "/_apis/connectionData"))?["authenticatedUser"]?["providerDisplayName"]);
        var projects = List((await ask.GetAsync(server + "/_apis/projects?$top=1000&api-version=6.0"))?["value"]);
        var repositories = List((await ask.GetAsync(server + "/_apis/git/repositories?api-version=6.0"))?["value"]);
        return new(account, [
            .. projects.Select(p => new ConnectionPlace(cloud + Text(p["name"]), null, null, true)),
            .. repositories.Where(r => !Is(r["isDisabled"])).Select(r => new ConnectionPlace($"{cloud}{Text(r["project"]?["name"])}/{Text(r["name"])}", null, Text(r["webUrl"]), false))]);
    }

    private static async Task<ConnectionContent> BitbucketAsync(Asker ask)
    {
        const string Api = "https://api.bitbucket.org/2.0";
        var account = Text((await ask.GetAsync(Api + "/user", mayFail: true))?["display_name"]); // A right of its own.
        var places = new List<ConnectionPlace>();
        var complete = true;
        foreach (var workspace in List((await ask.GetAsync(Api + "/user/workspaces?pagelen=100"))?["values"]).Select(w => Text(w["workspace"]?["slug"]) ?? Text(w["slug"])).OfType<string>())
        {
            var (all, whole) = await ask.PagesAsync(page => $"{Api}/repositories/{Uri.EscapeDataString(workspace)}?sort=-updated_on&pagelen=100&page={page}", "values");
            complete &= whole;
            places.AddRange(all.Select(r => new ConnectionPlace(Text(r["full_name"])!, null, Text(r["links"]?["html"]?["href"]), false)));
        }

        return new(account, places, complete);
    }

    private static async Task<ConnectionContent> BitbucketServerAsync(Asker ask, string api)
    {
        var (all, complete) = await ask.PagesAsync(page => $"{api}/repos?limit=100&start={(page - 1) * 100}", "values");
        return new(null, [.. all.Select(r => new ConnectionPlace($"{Text(r["project"]?["key"])}/{Text(r["slug"])}", Text(r["name"]),
            List(r["links"]?["clone"]).Where(l => Text(l["name"]) is "http" or "https").Select(l => Text(l["href"])).FirstOrDefault(), false))], complete);
    }

    private static async Task<ConnectionContent> GiteaAsync(Asker ask, string api)
    {
        var account = Text((await ask.GetAsync(api + "/user", mayFail: true))?["login"]);
        var (all, complete) = await ask.PagesAsync(page => $"{api}/user/repos?limit=50&page={page}");
        return new(account, [.. all.Where(r => !Is(r["archived"])).Select(r => new ConnectionPlace(
            Text(r["full_name"])!, null, Text(r["html_url"]), Is(r["has_issues"]), !Is(r["permissions"]?["push"])))], complete);
    }

    private static async Task<ConnectionContent> LinearAsync(Asker ask, string url)
    {
        var data = (await ask.GetAsync(url, new { query = "{ viewer { name } teams(first: 200) { nodes { key name } pageInfo { hasNextPage } } }" }))?["data"];
        return new(Text(data?["viewer"]?["name"]), Projects(data?["teams"]?["nodes"], "key", "name"), !Is(data?["teams"]?["pageInfo"]?["hasNextPage"]));
    }

    private static async Task<ConnectionContent> YouTrackAsync(Asker ask, string api)
    {
        var all = List(await ask.GetAsync(api + "/admin/projects?fields=shortName,name,archived&$top=500"));
        return new(Text((await ask.GetAsync(api + "/users/me?fields=login"))?["login"]),
            [.. all.Where(p => !Is(p["archived"])).Select(p => new ConnectionPlace(Text(p["shortName"])!, Text(p["name"]), null, true))], all.Count < 500);
    }

    private static async Task<ConnectionContent> OpenProjectAsync(Asker ask, string api)
    {
        var answer = await ask.GetAsync(api + "/projects?pageSize=500");
        var places = Projects(answer?["_embedded"]?["elements"], "identifier", "name");
        return new(Text((await ask.GetAsync(api + "/users/me"))?["name"]), places, Number(answer?["total"]) <= places.Count);
    }

    private static async Task<ConnectionContent> RedmineAsync(Asker ask, string server)
    {
        var (all, complete) = await ask.PagesAsync(page => $"{server}/projects.json?limit=100&offset={(page - 1) * 100}", "projects");
        return new(Text((await ask.GetAsync(server + "/users/current.json"))?["user"]?["login"]), [.. all.Select(p => new ConnectionPlace(Text(p["identifier"])!, Text(p["name"]), null, true))], complete);
    }

    private static List<ConnectionPlace> Projects(JsonNode? list, string key, string title) =>
        [.. List(list).Select(p => new ConnectionPlace(Text(p[key])!, Text(p[title]), null, true))];

    private static List<JsonNode> List(JsonNode? node) => node is JsonArray all ? [.. all.OfType<JsonNode>()] : [];

    private static string? Text(JsonNode? node) => node is JsonValue value ? value.ToString() : null;

    private static bool Is(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var yes) && yes;

    private static int Number(JsonNode? node) => int.TryParse(Text(node), CultureInfo.InvariantCulture, out var number) ? number : 0;

    private sealed class Asker(HttpClient http, ConnectionKind kind, string token, CancellationToken cancellationToken)
    {
        public async Task<JsonNode?> GetAsync(string url, object? body = null, bool mayFail = false)
        {
            using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, url);
            request.Headers.Accept.ParseAdd("application/json");
            // Bitbucket has no backlog, and takes the token like most do.
            TrackerToken.Authorize(Enum.TryParse<BacklogSourceType>(kind.ToString(), out var type) ? type : BacklogSourceType.GitHub, request.Headers, token);
            request.Content = body is null ? null : JsonContent.Create(body);
            using var response = await http.SendAsync(request, cancellationToken);
            if (mayFail && !response.IsSuccessStatusCode)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            return await JsonNode.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        }

        /// <param name="list">Name of the list in the answer; null when the answer is the list.</param>
        public async Task<(List<JsonNode> All, bool IsComplete)> PagesAsync(Func<int, string> url, string? list = null)
        {
            var (all, full) = (new List<JsonNode>(), 0);
            for (var page = 1; page <= MaxPages; page++)
            {
                var answer = await this.GetAsync(url(page));
                var found = List(list is null ? answer : answer?[list]);
                all.AddRange(found);
                // A server may give fewer than asked for, so the first page tells what a full one is.
                if (found.Count == 0 || found.Count < full)
                {
                    return (all, true);
                }

                full = found.Count;
            }

            return (all, false);
        }
    }
}
