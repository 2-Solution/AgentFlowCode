namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Domain;

/// <summary>Open issues of a repository at Gitea or Forgejo.</summary>
public sealed class GiteaBacklogSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    protected override int PageSize => 50; // More is not given by default.

    /// <summary>The repository in the API.</summary>
    public static string? Repository(ProjectBacklog backlog) =>
        TrackerToken.Server(backlog) is { } server && backlog.ProjectKey?.Trim().Trim('/').Split('/') is [{ Length: > 0 } owner, { Length: > 0 } name]
            ? $"{server}/api/v1/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}" : null;

    protected override string? Address(ProjectBacklog backlog) => Repository(backlog);

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor) =>
        new(HttpMethod.Get, $"{address}/issues?state=open&type=issues&limit={this.PageSize}&page={page}");

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses) => answer.AsArray().Select(issue =>
    {
        var labels = List(issue!["labels"]).Select(l => Text(l!["name"])!).ToList();
        return new BacklogItem
        {
            ExternalId = $"#{issue["number"]}", ItemTypeName = "Issue", Labels = labels, Title = Text(issue["title"]) ?? string.Empty, Description = Text(issue["body"]),
            State = BacklogItemStateMapping.FromGitHub(Text(issue["state"]), labels),
        };
    });
}

/// <summary>Issues of a Linear team that are neither done nor cancelled.</summary>
public sealed class LinearBacklogSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    private const string Query = """
        query($team: String!, $after: String) { issues(first: 100, after: $after, filter: { team: { key: { eq: $team } }, state: { type: { nin: ["completed", "canceled", "duplicate"] } } }) {
          nodes { identifier title description labels { nodes { name } } state { type } parent { identifier } } pageInfo { hasNextPage endCursor } } }
        """;

    public static string Api(ProjectBacklog backlog) => (TrackerToken.Server(backlog) ?? "https://api.linear.app") + "/graphql";

    public static BacklogItemState StateOf(string? type) => type switch
    {
        "started" => BacklogItemState.InProgress,
        "completed" => BacklogItemState.Done,
        "canceled" or "duplicate" => BacklogItemState.Closed,
        _ => BacklogItemState.Open,
    };

    protected override string? Address(ProjectBacklog backlog) => string.IsNullOrWhiteSpace(backlog.ProjectKey) ? null : Api(backlog);

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor) =>
        new(HttpMethod.Post, address) { Content = JsonContent.Create(new { query = Query, variables = new { team = backlog.ProjectKey!.Trim(), after = cursor } }) };

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses) =>
        List(answer["data"]?["issues"]?["nodes"]).Select(issue => new BacklogItem
        {
            ExternalId = Text(issue!["identifier"]), ItemTypeName = "Issue", Labels = [.. List(issue["labels"]?["nodes"]).Select(l => Text(l!["name"])!)],
            Title = Text(issue["title"]) ?? string.Empty, Description = Text(issue["description"]), State = StateOf(Text(issue["state"]?["type"])),
            ParentKey = Text(issue["parent"]?["identifier"]),
        });

    protected override (bool Known, string? Cursor) Next(JsonNode answer) =>
        answer["data"]?["issues"]?["pageInfo"] is { } info ? (true, Text(info["hasNextPage"]) == "true" ? Text(info["endCursor"]) : null) : throw new InvalidOperationException("No page.");
}

/// <summary>Unresolved issues of a YouTrack project.</summary>
public sealed class YouTrackBacklogSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    public const string StateFields = "fields=field(name),bundle(values(name,isResolved,ordinal))&$top=100";

    /// <summary>The field that carries the state: "State", or "Stage" in newer projects.</summary>
    public static (string Name, IReadOnlyList<TrackerStatus> Statuses)? StateField(JsonNode answer) => List(answer)
        .Where(f => List(f!["bundle"]?["values"]).Any(v => v!["isResolved"] is not null))
        .Select(f => (Text(f!["field"]?["name"])!, (IReadOnlyList<TrackerStatus>)[.. List(f["bundle"]!["values"]).OrderBy(v => (int?)v!["ordinal"] ?? 0)
            .Select(v => new TrackerStatus(Text(v!["name"])!, Text(v["name"])!, Text(v["isResolved"]) == "true"))]))
        .Cast<(string, IReadOnlyList<TrackerStatus>)?>().FirstOrDefault();

    protected override string? Address(ProjectBacklog backlog) =>
        TrackerToken.Server(backlog) is { } server && backlog.ProjectKey?.Trim() is { Length: > 0 } key && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? server + "/api" : null;

    protected override string StatusAddress(string address, ProjectBacklog backlog) => $"{address}/admin/projects/{backlog.ProjectKey!.Trim()}/customFields?{StateFields}";

    protected override IReadOnlyList<TrackerStatus> Statuses(JsonNode answer) => StateField(answer)?.Statuses ?? [];

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor) =>
        new(HttpMethod.Get, $"{address}/issues?query={Uri.EscapeDataString($"project: {{{backlog.ProjectKey!.Trim()}}} #Unresolved sort by: created asc")}"
            + $"&fields=idReadable,summary,description,tags(name),customFields(name,value(name,isResolved)),parent(issues(idReadable)),links(issues(idReadable))&$top={this.PageSize}&$skip={(page - 1) * this.PageSize}");

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses) => answer.AsArray().Select(issue =>
    {
        var fields = List(issue!["customFields"]).Where(f => f!["value"] is JsonObject).ToList();
        var parent = List(issue["parent"]?["issues"]).Select(p => Text(p!["idReadable"])).FirstOrDefault();
        return new BacklogItem
        {
            ParentKey = parent, LinkKeys = [.. List(issue["links"]).SelectMany(l => List(l!["issues"])).Select(l => Text(l!["idReadable"])).OfType<string>().Where(k => k != parent).Distinct()],
            ExternalId = Text(issue["idReadable"]), Title = Text(issue["summary"]) ?? string.Empty, Description = Text(issue["description"]),
            ItemTypeName = Text(fields.Find(f => Text(f!["name"]) == "Type")?["value"]!["name"]) ?? "Task",
            Labels = [.. List(issue["tags"]).Select(t => Text(t!["name"])!)],
            State = statuses.StateOf(fields.Select(f => Text(f!["value"]!["name"])).FirstOrDefault(n => statuses.Any(s => s.Id == n))),
        };
    });
}

/// <summary>Open work packages of an OpenProject project.</summary>
public sealed class OpenProjectBacklogSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    public static IReadOnlyList<TrackerStatus> ReadStatuses(JsonNode answer) => [.. List(answer["_embedded"]?["elements"])
        .OrderBy(s => (int?)s!["position"] ?? 0).Select(s => new TrackerStatus(Text(s!["_links"]?["self"]?["href"])!, Text(s["name"])!, Text(s["isClosed"]) == "true"))];

    protected override string? Address(ProjectBacklog backlog) =>
        TrackerToken.Server(backlog) is { } server && !string.IsNullOrWhiteSpace(backlog.ProjectKey) ? server + "/api/v3" : null;

    protected override string StatusAddress(string address, ProjectBacklog backlog) => address + "/statuses";

    protected override IReadOnlyList<TrackerStatus> Statuses(JsonNode answer) => ReadStatuses(answer);

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor) =>
        new(HttpMethod.Get, $"{address}/projects/{Uri.EscapeDataString(backlog.ProjectKey!.Trim())}/work_packages?pageSize={this.PageSize}&offset={page}"
            + $"&filters={Uri.EscapeDataString("""[{"status":{"operator":"o","values":[]}},{"subprojectId":{"operator":"!*","values":[]}}]""")}&sortBy={Uri.EscapeDataString("""[["id","asc"]]""")}");

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses) =>
        (answer["_embedded"]?["elements"] ?? throw new InvalidOperationException("No list.")).AsArray().Select(ticket => new BacklogItem
        {
            ExternalId = $"#{ticket!["id"]}", ItemTypeName = Text(ticket["_links"]?["type"]?["title"]) ?? "Task", Title = Text(ticket["subject"]) ?? string.Empty,
            Description = Text(ticket["description"]?["raw"]), State = statuses.StateOf(Text(ticket["_links"]?["status"]?["href"])),
            ParentKey = Text(ticket["_links"]?["parent"]?["href"]) is { Length: > 0 } parent ? "#" + parent.Split('/')[^1] : null,
        });
}

/// <summary>Open issues of a Redmine project.</summary>
public sealed class RedmineBacklogSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    public static IReadOnlyList<TrackerStatus> ReadStatuses(JsonNode answer) => [.. List(answer["issue_statuses"])
        .Select(s => new TrackerStatus(Text(s!["id"])!, Text(s["name"])!, Text(s["is_closed"]) == "true"))];

    protected override string? Address(ProjectBacklog backlog) => string.IsNullOrWhiteSpace(backlog.ProjectKey) ? null : TrackerToken.Server(backlog);

    protected override string StatusAddress(string address, ProjectBacklog backlog) => address + "/issue_statuses.json";

    protected override IReadOnlyList<TrackerStatus> Statuses(JsonNode answer) => ReadStatuses(answer);

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor) =>
        new(HttpMethod.Get, $"{address}/issues.json?project_id={Uri.EscapeDataString(backlog.ProjectKey!.Trim())}&subproject_id=!*&status_id=open&sort=id&limit={this.PageSize}&offset={(page - 1) * this.PageSize}");

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses) =>
        (answer["issues"] ?? throw new InvalidOperationException("No list.")).AsArray().Select(issue => new BacklogItem
        {
            ExternalId = $"#{issue!["id"]}", ItemTypeName = Text(issue["tracker"]?["name"]) ?? "Issue", Title = Text(issue["subject"]) ?? string.Empty,
            Description = Text(issue["description"]), State = statuses.StateOf(Text(issue["status"]?["id"])),
            ParentKey = Text(issue["parent"]?["id"]) is { Length: > 0 } parent ? "#" + parent : null,
        });
}

/// <summary>Active records of a ServiceNow table, of one assignment group when the key names it ("incident/Web team").</summary>
public sealed class ServiceNowBacklogSource(IHttpClientFactory clients) : PagedBacklogSource(clients)
{
    public static (string Table, string? Group) KeyOf(ProjectBacklog backlog) =>
        backlog.ProjectKey?.Trim().Split('/', 2) is [var table, var group] ? (table, group) : (backlog.ProjectKey?.Trim() ?? string.Empty, null);

    protected override string? Address(ProjectBacklog backlog) =>
        TrackerToken.Server(backlog) is { } server && KeyOf(backlog) is { Table: { Length: > 0 } table, Group: var group }
        && table.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && group?.Contains('^') != true ? $"{server}/api/now/table/{table}" : null;

    protected override HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor)
    {
        var query = "active=true" + (KeyOf(backlog).Group is { } group ? $"^assignment_group.name={group}" : string.Empty) + "^ORDERBYsys_created_on";
        return new(HttpMethod.Get, $"{address}?sysparm_query={Uri.EscapeDataString(query)}&sysparm_fields=number,short_description,description,state,sys_class_name"
            + $"&sysparm_display_value=false&sysparm_exclude_reference_link=true&sysparm_limit={this.PageSize}&sysparm_offset={(page - 1) * this.PageSize}");
    }

    protected override IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses) =>
        (answer["result"] ?? throw new InvalidOperationException("No list.")).AsArray().Select(record => new BacklogItem
        {
            ExternalId = Text(record!["number"]), ItemTypeName = Text(record["sys_class_name"]) ?? "Task", Title = Text(record["short_description"]) ?? string.Empty,
            Description = Text(record["description"]), State = Text(record["state"]) == "2" ? BacklogItemState.InProgress : BacklogItemState.Open,
        });
}
