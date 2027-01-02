namespace AgentFlowCode.Infrastructure.Backlogs;

using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentFlowCode.Application.Backlogs;

/// <summary>Reads single tickets, their links and comments (ADR 0067). Nothing of it is stored.</summary>
public sealed partial class Trackers
{
    /// <summary>Who reads more comments than these loses the thread; the newest are kept.</summary>
    private const int MaxComments = 100;

    private static string? Text(JsonNode? node) => node is null or JsonObject or JsonArray ? null : node.ToString() is { Length: > 0 } text ? text : null;

    private static JsonArray List(JsonNode? node) => node as JsonArray ?? [];

    private static DateTimeOffset? Time(JsonNode? node) => Text(node) switch
    {
        null => null,
        var text when long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds),
        var text => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null,
    };

    private static List<TicketComment> Comments(IEnumerable<TicketComment?> comments) =>
        [.. comments.OfType<TicketComment>().Where(c => c.Text.Length > 0).OrderBy(c => c.At).TakeLast(MaxComments)];

    /// <summary>The same ticket may be linked in more than one way; the one that says more comes first.</summary>
    private static List<TicketLink> Links(params IEnumerable<TicketLink?>[] links) => [.. links.SelectMany(l => l).OfType<TicketLink>().DistinctBy(l => l.Key)];

    /// <summary>Texts that come as HTML, as lines of plain text.</summary>
    private static string? Plain(string? html) => html is null ? null
        : WebUtility.HtmlDecode(Tag().Replace(Break().Replace(html, "\n"), string.Empty)).Trim();

    [GeneratedRegex("<(br|/p|/div|/li|/h[1-6]|/tr)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Break();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    private sealed partial class GitHub
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var at = $"{issues}/{Number(externalId)}";
            var issue = await this.SendAsync(HttpMethod.Get, at, null, cancellationToken, isOptional: true);
            if (issue["number"] is null)
            {
                return null;
            }

            // Servers of their own may not have these yet.
            Task<JsonNode> Of(string what) => this.SendAsync(HttpMethod.Get, $"{at}/{what}", null, cancellationToken, isOptional: true);
            var parent = Of("parent");
            var (children, blocked, blocking) = (Of("sub_issues?per_page=100"), Of("dependencies/blocked_by?per_page=100"), Of("dependencies/blocking?per_page=100"));
            await Task.WhenAll(parent, children, blocked, blocking);
            return new Ticket(
                $"#{issue["number"]}", Text(issue["title"]) ?? string.Empty, Text(issue["type"]?["name"]) ?? (issue["pull_request"] is null ? "Issue" : "Pull request"), Text(issue["state"]),
                Text(issue["body"]), [.. List(issue["labels"]).Select(l => Text(l!["name"])).OfType<string>()],
                Links([Link(TicketLinkKind.Parent, await parent)], All(TicketLinkKind.Child, await children), All(TicketLinkKind.BlockedBy, await blocked), All(TicketLinkKind.Blocks, await blocking)));

            IEnumerable<TicketLink?> All(string kind, JsonNode found) => List(found).Select(i => Link(kind, i));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List(await this.SendAsync(HttpMethod.Get, $"{issues}/{Number(externalId)}/comments?per_page=100", null, cancellationToken))
                .Select(c => new TicketComment(Text(c!["user"]?["login"]) ?? "?", Time(c["created_at"]), Text(c["body"]) ?? string.Empty)));

        /// <summary>One of another repository is not reachable with "#12".</summary>
        private TicketLink? Link(string kind, JsonNode? issue) =>
            issue?["number"] is { } number && Text(issue["url"])?.StartsWith(issues + "/", StringComparison.OrdinalIgnoreCase) == true
                ? new TicketLink(kind, $"#{number}", Text(issue["title"]), Text(issue["state"])) : null;
    }

    private sealed partial class GitLab
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var at = $"{issues}/{Number(externalId)}";
            var issue = await this.SendAsync(HttpMethod.Get, at, null, cancellationToken, isOptional: true);
            if (issue["iid"] is null)
            {
                return null;
            }

            var links = List(await this.SendAsync(HttpMethod.Get, $"{at}/links", null, cancellationToken, isOptional: true));
            return new Ticket(
                $"#{issue["iid"]}", Text(issue["title"]) ?? string.Empty, Text(issue["issue_type"]) ?? "issue", Text(issue["state"]), Text(issue["description"]),
                [.. List(issue["labels"]).Select(Text).OfType<string>()],
                Links(links.Where(l => Text(l!["project_id"]) == Text(issue["project_id"])).Select(l => new TicketLink(
                    Text(l!["link_type"]) switch { "blocks" => TicketLinkKind.Blocks, "is_blocked_by" => TicketLinkKind.BlockedBy, _ => TicketLinkKind.Related },
                    $"#{l["iid"]}", Text(l["title"]), Text(l["state"])))));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List(await this.SendAsync(HttpMethod.Get, $"{issues}/{Number(externalId)}/notes?per_page=100&order_by=created_at&sort=desc", null, cancellationToken))
                .Where(n => Text(n!["system"]) != "true").Select(n => new TicketComment(Text(n!["author"]?["name"]) ?? "?", Time(n["created_at"]), Text(n["body"]) ?? string.Empty)));
    }

    private sealed partial class Jira
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var issue = await this.SendAsync(
                HttpMethod.Get, $"{this.Issue(externalId)}?fields=summary,description,issuetype,labels,status,parent,subtasks,issuelinks", null, cancellationToken, isOptional: true);
            if (issue["fields"] is not { } fields)
            {
                return null;
            }

            static TicketLink? Link(string kind, JsonNode? other) =>
                Text(other?["key"]) is { } key ? new TicketLink(kind, key, Text(other!["fields"]?["summary"]), Text(other["fields"]?["status"]?["name"])) : null;
            return new Ticket(
                Text(issue["key"]) ?? externalId, Text(fields["summary"]) ?? string.Empty, Text(fields["issuetype"]?["name"]) ?? "Task", Text(fields["status"]?["name"]), Text(fields["description"]),
                [.. List(fields["labels"]).Select(Text).OfType<string>()],
                Links(
                    [Link(TicketLinkKind.Parent, fields["parent"])],
                    List(fields["subtasks"]).Select(s => Link(TicketLinkKind.Child, s)),
                    // The words are free in Jira, and say it in the right direction.
                    List(fields["issuelinks"]).Select(l => l!["outwardIssue"] is { } to
                        ? Link(KindOf(Text(l["type"]?["outward"])), to) : Link(KindOf(Text(l["type"]?["inward"])), l["inwardIssue"]))));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List((await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}/comment?orderBy=-created&maxResults={MaxComments}", null, cancellationToken))["comments"])
                .Select(c => new TicketComment(Text(c!["author"]?["displayName"]) ?? "?", Time(c["created"]), Text(c["body"]) ?? string.Empty)));

        private static string KindOf(string? words) => words switch
        {
            null => TicketLinkKind.Related,
            "is blocked by" => TicketLinkKind.BlockedBy,
            "relates to" => TicketLinkKind.Related,
            _ => words,
        };
    }

    private sealed partial class AzureDevOps
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var ticket = await this.SendAsync(HttpMethod.Get, $"{api}/workitems/{Number(externalId)}?$expand=relations&{Version}", null, cancellationToken, isOptional: true);
            if (ticket["fields"] is not { } fields)
            {
                return null;
            }

            return new Ticket(
                $"AB#{ticket["id"]}", Text(fields["System.Title"]) ?? string.Empty, Text(fields["System.WorkItemType"]) ?? "Task", Text(fields["System.State"]),
                Plain(Text(fields["System.Description"]) ?? Text(fields["Microsoft.VSTS.TCM.ReproSteps"])),
                [.. AzureDevOpsBacklogSource.SplitTags(Text(fields["System.Tags"]))],
                Links(List(ticket["relations"]).Select(r => Text(r!["url"]) is { } url && url.Contains("/workItems/", StringComparison.OrdinalIgnoreCase)
                    ? new TicketLink(
                        Text(r["rel"]) switch
                        {
                            "System.LinkTypes.Hierarchy-Reverse" => TicketLinkKind.Parent,
                            "System.LinkTypes.Hierarchy-Forward" => TicketLinkKind.Child,
                            "System.LinkTypes.Dependency-Forward" => TicketLinkKind.Blocks,
                            "System.LinkTypes.Dependency-Reverse" => TicketLinkKind.BlockedBy,
                            "System.LinkTypes.Related" => TicketLinkKind.Related,
                            var other => Text(r["attributes"]?["name"]) ?? other ?? TicketLinkKind.Related,
                        },
                        "AB#" + url[(url.LastIndexOf('/') + 1)..]) : null)));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List((await this.SendAsync(HttpMethod.Get, $"{api}/workItems/{Number(externalId)}/comments?$top={MaxComments}&order=desc&api-version=7.1-preview.4", null, cancellationToken))["comments"])
                .Select(c => new TicketComment(Text(c!["createdBy"]?["displayName"]) ?? "?", Time(c["createdDate"]), Plain(Text(c["text"])) ?? string.Empty)));
    }

    private sealed partial class Gitea
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var issue = await this.SendAsync(HttpMethod.Get, this.Issue(externalId), null, cancellationToken, isOptional: true);
            if (issue["number"] is null)
            {
                return null;
            }

            async Task<IEnumerable<TicketLink?>> OfAsync(string what, string kind) =>
                List(await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}/{what}?limit=50", null, cancellationToken, isOptional: true))
                    .Where(i => Text(i!["repository"]?["full_name"]) is not { } name || name == Text(issue["repository"]?["full_name"]))
                    .Select(i => new TicketLink(kind, $"#{i!["number"]}", Text(i["title"]), Text(i["state"])));
            return new Ticket(
                $"#{issue["number"]}", Text(issue["title"]) ?? string.Empty, "Issue", Text(issue["state"]), Text(issue["body"]),
                [.. List(issue["labels"]).Select(l => Text(l!["name"])).OfType<string>()],
                Links(await OfAsync("dependencies", TicketLinkKind.BlockedBy), await OfAsync("blocks", TicketLinkKind.Blocks)));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List(await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}/comments", null, cancellationToken))
                .Select(c => new TicketComment(Text(c!["user"]?["login"]) ?? "?", Time(c["created_at"]), Text(c["body"]) ?? string.Empty)));
    }

    private sealed partial class Linear
    {
        private const string Other = "identifier title state { name }";

        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            // Asked as a list, which is empty where a single one would be an error.
            var cut = externalId.LastIndexOf('-');
            if (cut < 1 || !int.TryParse(externalId[(cut + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return null;
            }

            var found = await this.AskAsync(
                $$"""
                query($team: String!, $number: Float!) { issues(first: 1, filter: { team: { key: { eq: $team } }, number: { eq: $number } }) { nodes {
                  identifier title description state { name } labels { nodes { name } } parent { {{Other}} } children(first: 100) { nodes { {{Other}} } }
                  relations(first: 100) { nodes { type relatedIssue { {{Other}} } } } inverseRelations(first: 100) { nodes { type issue { {{Other}} } } } } } }
                """,
                new JsonObject { ["team"] = externalId[..cut], ["number"] = number }, cancellationToken);
            if (List(found["issues"]?["nodes"]).FirstOrDefault() is not { } issue)
            {
                return null;
            }

            static TicketLink? Link(string kind, JsonNode? other) => Text(other?["identifier"]) is { } key ? new TicketLink(kind, key, Text(other!["title"]), Text(other["state"]?["name"])) : null;
            static string KindOf(JsonNode? type, bool isInverse) => Text(type) switch
            {
                "blocks" => isInverse ? TicketLinkKind.BlockedBy : TicketLinkKind.Blocks,
                "duplicate" => isInverse ? "duplicated by" : TicketLinkKind.Duplicates,
                _ => TicketLinkKind.Related,
            };
            return new Ticket(
                Text(issue["identifier"])!, Text(issue["title"]) ?? string.Empty, "Issue", Text(issue["state"]?["name"]), Text(issue["description"]),
                [.. List(issue["labels"]?["nodes"]).Select(l => Text(l!["name"])).OfType<string>()],
                Links(
                    [Link(TicketLinkKind.Parent, issue["parent"])],
                    List(issue["children"]?["nodes"]).Select(c => Link(TicketLinkKind.Child, c)),
                    List(issue["relations"]?["nodes"]).Select(r => Link(KindOf(r!["type"], false), r["relatedIssue"])),
                    List(issue["inverseRelations"]?["nodes"]).Select(r => Link(KindOf(r!["type"], true), r["issue"]))));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List((await this.AskAsync(
                "query($id: String!) { issue(id: $id) { comments(last: 100) { nodes { body createdAt user { displayName } } } } }",
                new JsonObject { ["id"] = externalId }, cancellationToken))["issue"]?["comments"]?["nodes"])
                .Select(c => new TicketComment(Text(c!["user"]?["displayName"]) ?? "?", Time(c["createdAt"]), Text(c["body"]) ?? string.Empty)));
    }

    private sealed partial class YouTrack
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var issue = await this.SendAsync(
                HttpMethod.Get,
                $"{api}/issues/{Uri.EscapeDataString(externalId)}?fields=idReadable,summary,description,tags(name),customFields(name,value(name)),"
                    + "links(direction,linkType(name,sourceToTarget,targetToSource),issues(idReadable,summary,resolved))",
                null, cancellationToken, isOptional: true);
            if (Text(issue["idReadable"]) is not { } key)
            {
                return null;
            }

            string? Field(params string[] names) => names.Select(n => List(issue["customFields"]).FirstOrDefault(f => Text(f!["name"]) == n)?["value"] is JsonObject value ? Text(value["name"]) : null).FirstOrDefault(v => v is not null);
            return new Ticket(
                key, Text(issue["summary"]) ?? string.Empty, Field("Type") ?? "Task", Field("State", "Stage"), Text(issue["description"]),
                [.. List(issue["tags"]).Select(t => Text(t!["name"])).OfType<string>()],
                Links(List(issue["links"]).SelectMany(l => List(l!["issues"]).Select(i => Text(i!["idReadable"]) is { } other
                    ? new TicketLink(KindOf(Text(l["linkType"]?["name"]), Text(l["direction"]) != "INWARD", l["linkType"]!), other, Text(i["summary"]), Text(i["resolved"]) is null ? "open" : "resolved") : null))));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List(await this.SendAsync(
                HttpMethod.Get, $"{api}/issues/{Uri.EscapeDataString(externalId)}/comments?fields=text,created,deleted,author(fullName)&$top=500", null, cancellationToken))
                .Where(c => Text(c!["deleted"]) != "true").Select(c => new TicketComment(Text(c!["author"]?["fullName"]) ?? "?", Time(c["created"]), Text(c["text"]) ?? string.Empty)));

        /// <summary>"Subtask" reads "parent for" from the side it starts at.</summary>
        private static string KindOf(string? name, bool isOutward, JsonNode type) => (name, isOutward) switch
        {
            ("Subtask", true) => TicketLinkKind.Child,
            ("Subtask", false) => TicketLinkKind.Parent,
            ("Depend", true) => TicketLinkKind.Blocks,
            ("Depend", false) => TicketLinkKind.BlockedBy,
            ("Relates", _) => TicketLinkKind.Related,
            _ => Text(type[isOutward ? "sourceToTarget" : "targetToSource"]) ?? name ?? TicketLinkKind.Related,
        };
    }

    private sealed partial class OpenProject
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            var at = $"{api}/work_packages/{Number(externalId)}";
            var ticket = await this.SendAsync(HttpMethod.Get, at, null, cancellationToken, isOptional: true);
            if (ticket["id"] is null)
            {
                return null;
            }

            static TicketLink? Link(string kind, JsonNode? other) => Text(other?["href"]) is { } href ? new TicketLink(kind, "#" + href.Split('/')[^1], Text(other!["title"])) : null;
            var me = Number(externalId).ToString(CultureInfo.InvariantCulture);
            var links = ticket["_links"];
            var filter = new JsonArray(new JsonObject { ["involved"] = new JsonObject { ["operator"] = "=", ["values"] = new JsonArray(me) } }).ToJsonString();
            var relations = List((await this.SendAsync(HttpMethod.Get, $"{api}/relations?filters={Uri.EscapeDataString(filter)}", null, cancellationToken, isOptional: true))["_embedded"]?["elements"]);
            return new Ticket(
                $"#{ticket["id"]}", Text(ticket["subject"]) ?? string.Empty, Text(links?["type"]?["title"]) ?? "Task", Text(links?["status"]?["title"]), Text(ticket["description"]?["raw"]), [],
                Links(
                    [Link(TicketLinkKind.Parent, links?["parent"])],
                    List(links?["children"]).Select(c => Link(TicketLinkKind.Child, c)),
                    relations.Select(r => Text(r!["_links"]?["from"]?["href"])?.Split('/')[^1] == me
                        ? Link(KindOf(Text(r["type"])), r["_links"]!["to"]) : Link(KindOf(Text(r["reverseType"])), r["_links"]?["from"]))));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List((await this.SendAsync(HttpMethod.Get, $"{api}/work_packages/{Number(externalId)}/activities", null, cancellationToken))["_embedded"]?["elements"])
                .Select(a => new TicketComment(Text(a!["_links"]?["user"]?["title"]) ?? "?", Time(a["createdAt"]), Text(a["comment"]?["raw"]) ?? string.Empty)));

        private static string KindOf(string? type) => type switch { null or "relates" => TicketLinkKind.Related, "blocked" => TicketLinkKind.BlockedBy, _ => type };
    }

    private sealed partial class Redmine
    {
        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            if ((await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}?include=children,relations", null, cancellationToken, isOptional: true))["issue"] is not { } issue)
            {
                return null;
            }

            var me = Text(issue["id"]);
            return new Ticket(
                $"#{me}", Text(issue["subject"]) ?? string.Empty, Text(issue["tracker"]?["name"]) ?? "Issue", Text(issue["status"]?["name"]), Text(issue["description"]), [],
                Links(
                    [Text(issue["parent"]?["id"]) is { } parent ? new TicketLink(TicketLinkKind.Parent, "#" + parent) : null],
                    List(issue["children"]).Select(c => new TicketLink(TicketLinkKind.Child, $"#{c!["id"]}", Text(c["subject"]))),
                    List(issue["relations"]).Select(r => Text(r!["issue_id"]) == me
                        ? new TicketLink(KindOf(Text(r["relation_type"]), true), $"#{r["issue_to_id"]}") : new TicketLink(KindOf(Text(r["relation_type"]), false), $"#{r["issue_id"]}"))));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            Comments(List((await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}?include=journals", null, cancellationToken))["issue"]?["journals"])
                .Select(j => new TicketComment(Text(j!["user"]?["name"]) ?? "?", Time(j["created_on"]), Text(j["notes"]) ?? string.Empty)));

        private static string KindOf(string? type, bool isOutward) => (type, isOutward) switch
        {
            ("blocks", false) => TicketLinkKind.BlockedBy,
            ("duplicates", false) => "duplicated by",
            ("precedes", false) => "follows",
            (null or "relates", _) => TicketLinkKind.Related,
            _ => type!,
        };
    }

    private sealed partial class ServiceNow
    {
        private const string Fields = "sysparm_display_value=all&sysparm_exclude_reference_link=true";

        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken)
        {
            if (await this.FindAsync(externalId, cancellationToken) is not { } record)
            {
                return null;
            }

            static string? Shown(JsonNode? field) => Text(field?["display_value"]);
            var children = List((await this.SendAsync(
                HttpMethod.Get, $"{table}?sysparm_query=parent={Text(record["sys_id"]?["value"])}&sysparm_fields=number,short_description,state&sysparm_limit=100&{Fields}", null, cancellationToken, isOptional: true))["result"]);
            return new Ticket(
                Shown(record["number"]) ?? externalId, Shown(record["short_description"]) ?? string.Empty, Text(record["sys_class_name"]?["value"]) ?? "Task", Shown(record["state"]), Shown(record["description"]), [],
                Links(
                    [Shown(record["parent"]) is { } parent ? new TicketLink(TicketLinkKind.Parent, parent) : null],
                    children.Select(c => Shown(c!["number"]) is { } key ? new TicketLink(TicketLinkKind.Child, key, Shown(c["short_description"]), Shown(c["state"])) : null)));
        }

        public async Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken)
        {
            var record = await this.FindAsync(externalId, cancellationToken) ?? throw new InvalidOperationException($"ServiceNow does not know {externalId}.");
            var journal = table[..table.LastIndexOf('/')] + "/sys_journal_field";
            var query = Uri.EscapeDataString($"element_id={Text(record["sys_id"]?["value"])}^elementINcomments,work_notes^ORDERBYDESCsys_created_on");
            return Comments(List((await this.SendAsync(
                HttpMethod.Get, $"{journal}?sysparm_query={query}&sysparm_fields=value,sys_created_by,sys_created_on&sysparm_limit={MaxComments}", null, cancellationToken))["result"])
                .Select(c => new TicketComment(Text(c!["sys_created_by"]) ?? "?", Time(c["sys_created_on"]), Text(c["value"]) ?? string.Empty)));
        }

        private async Task<JsonNode?> FindAsync(string externalId, CancellationToken cancellationToken) => List((await this.SendAsync(
            HttpMethod.Get, $"{table}?sysparm_query={Uri.EscapeDataString($"number={externalId.Replace("^", string.Empty, StringComparison.Ordinal)}")}"
                + $"&sysparm_fields=sys_id,number,short_description,description,state,sys_class_name,parent&sysparm_limit=1&{Fields}", null, cancellationToken))["result"]).FirstOrDefault();
    }

    /// <summary>It sends its tickets here; there is nothing to ask.</summary>
    private sealed partial class Webhook
    {
        public Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken) => Task.FromResult<Ticket?>(null);

        public Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("This system sends its tickets, but its comments cannot be read.");
    }
}
