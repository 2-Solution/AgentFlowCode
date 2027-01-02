namespace AgentFlowCode.Application.Backlogs;

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentFlowCode.Domain;

/// <summary>A project board of GitHub: "orgs/acme/projects/4" or "users/ada/projects/4", as in its address (ADR 0071).</summary>
public sealed partial record GithubBoard(bool IsOfOrganization, string Login, int Number)
{
    /// <summary>What a token needs for boards; the error of GitHub does not say it for both kinds of tokens.</summary>
    public const string NeededRight = "For project boards a classic token needs the scope 'project', a fine-grained one the organization permission 'Projects' to read and write.";

    /// <summary>The field that says how far a ticket is, and its choices.</summary>
    public const string StatusField = """field(name: "Status") { ... on ProjectV2SingleSelectField { id options { id name } } }""";

    /// <summary>Who owns it, as GraphQL names it.</summary>
    public string Owner => this.IsOfOrganization ? "organization" : "user";

    public string Key => $"{(this.IsOfOrganization ? "orgs" : "users")}/{this.Login}/projects/{this.Number}";

    /// <summary>Null when the key names no board but a repository.</summary>
    public static GithubBoard? Read(string? key) =>
        Form().Match(key?.Trim() ?? string.Empty) is { Success: true } match && int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? new GithubBoard(match.Groups[1].Value.Equals("orgs", StringComparison.OrdinalIgnoreCase), match.Groups[2].Value, number) : null;

    /// <summary>"acme/shop#12": a board has issues of several repositories.</summary>
    public static (string Owner, string Repository, int Number)? Issue(string key) =>
        Ticket().Match(key) is { Success: true } match && match.Groups[2].Value is not ("." or "..") && int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? (match.Groups[1].Value, match.Groups[2].Value, number) : null;

    /// <summary>"#12" in a ticket of a board means the repository of that ticket.</summary>
    public static string Within(string own, string key) => key.StartsWith('#') && Issue(own) is { } issue ? $"{issue.Owner}/{issue.Repository}{key}" : key;

    /// <summary>GraphQL of github.com, or of a server of one's own.</summary>
    public static string Api(ProjectBacklog backlog) => GithubBacklogSource.ApiBase(backlog) is var rest && rest == GithubBacklogSource.DefaultApiBase
        ? rest + "graphql" : rest.Replace("/api/v3/", "/api/graphql", StringComparison.Ordinal);

    /// <summary>The choices of the status field. Which of them ends a ticket only their names tell.</summary>
    public static IReadOnlyList<TrackerStatus> Statuses(JsonNode? board) => [.. (board?["field"]?["options"] as JsonArray ?? [])
        .Select(o => new TrackerStatus(o!["id"]!.ToString(), o["name"]!.ToString(), TrackerStatuses.IsFinished(o["name"]!.ToString())))];

    [GeneratedRegex(@"^(?:https?://[^/\s]+/)?(orgs|users)/([A-Za-z0-9][A-Za-z0-9_-]*)/projects/(\d+)(?:[/?#]\S*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Form();

    [GeneratedRegex(@"^([A-Za-z0-9][A-Za-z0-9_-]*)/([A-Za-z0-9_.-]+)#(\d+)$")]
    private static partial Regex Ticket();
}

/// <summary>The open issues on a project board, whatever repository they are in. Drafts and pull requests are no tickets.</summary>
public sealed class GithubBoardSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    protected override string? Address(ProjectBacklog backlog) => GithubBoard.Read(backlog.ProjectKey) is null ? null : GithubBoard.Api(backlog);

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor)
    {
        var board = GithubBoard.Read(backlog.ProjectKey)!;
        var query = $$"""
            query($login: String!, $number: Int!, $after: String) { owner: {{board.Owner}}(login: $login) { projectV2(number: $number) { {{GithubBoard.StatusField}}
              items(first: 100, after: $after) { pageInfo { hasNextPage endCursor } nodes { isArchived
                fieldValueByName(name: "Status") { ... on ProjectV2ItemFieldSingleSelectValue { optionId } }
                content { ... on Issue { number title body state repository { nameWithOwner } labels(first: 50) { nodes { name } } parent { number repository { nameWithOwner } } } } } } } } }
            """;
        return new(HttpMethod.Post, address) { Content = JsonContent.Create(new { query, variables = new { login = board.Login, number = board.Number, after = cursor } }) };
    }

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses)
    {
        var board = Board(answer);
        var choices = GithubBoard.Statuses(board);
        foreach (var item in List(board["items"]?["nodes"]))
        {
            if (item?["content"] is not JsonObject issue || KeyOf(issue) is not { } key || Text(issue["state"]) != "OPEN" || Text(item["isArchived"]) == "true")
            {
                continue;
            }

            List<string> labels = [.. List(issue["labels"]?["nodes"]).Select(l => Text(l!["name"])).OfType<string>()];
            yield return new BacklogItem
            {
                ExternalId = key, ItemTypeName = "Issue", Labels = labels, Title = Text(issue["title"]) ?? string.Empty, Description = Text(issue["body"]),
                State = Text(item["fieldValueByName"]?["optionId"]) is { } status ? choices.StateOf(status) : BacklogItemStateMapping.FromGitHub("open", labels),
                ParentKey = KeyOf(issue["parent"]),
            };
        }
    }

    protected override (bool Known, string? Cursor) Next(JsonNode answer) =>
        Board(answer)["items"]?["pageInfo"] is { } info ? (true, Text(info["hasNextPage"]) == "true" ? Text(info["endCursor"]) : null) : throw new InvalidOperationException("No page.");

    private static JsonNode Board(JsonNode answer) => answer["data"]?["owner"]?["projectV2"] ?? throw new InvalidOperationException("No board.");

    private static string? KeyOf(JsonNode? issue) => Text(issue?["repository"]?["nameWithOwner"]) is { } repository && Text(issue!["number"]) is { } number ? $"{repository}#{number}" : null;
}
