namespace AgentFlowCode.Infrastructure.Backlogs;

using System.Text.Json.Nodes;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;

/// <summary>Gitea, Linear, YouTrack, OpenProject, Redmine, ServiceNow and any system over its own address (ADR 0057).</summary>
public sealed partial class Trackers
{
    private static ITracker More(HttpClient http, ProjectBacklog backlog, string token)
    {
        void Authorize(System.Net.Http.Headers.HttpRequestHeaders headers)
        {
            if (token.Length > 0)
            {
                TrackerToken.Authorize(backlog.SourceType, headers, token);
            }
        }

        string Server() => TrackerToken.Server(backlog) ?? throw NotSetUp();
        return backlog.SourceType switch
        {
            BacklogSourceType.Gitea => new Gitea(http, GiteaBacklogSource.Repository(backlog) ?? throw NotSetUp(), Authorize),
            BacklogSourceType.Linear => new Linear(http, LinearBacklogSource.Api(backlog), Authorize),
            BacklogSourceType.YouTrack => new YouTrack(http, Server() + "/api", backlog.ProjectKey!.Trim(), Authorize),
            BacklogSourceType.OpenProject => new OpenProject(http, Server() + "/api/v3", Authorize),
            BacklogSourceType.Redmine => new Redmine(http, Server(), Authorize),
            BacklogSourceType.ServiceNow => new ServiceNow(http, $"{Server()}/api/now/table/{ServiceNowBacklogSource.KeyOf(backlog).Table}", Authorize),
            BacklogSourceType.Webhook => new Webhook(
                http, TrackerToken.Server(backlog) ?? throw new InvalidOperationException("The connection has no address to report changes to."), backlog.Id, Authorize),
            _ => throw new InvalidOperationException("A local backlog has no tracker."),
        };
    }

    private static InvalidOperationException NoStatus(BacklogItemState state) => new($"The tracker has no status that fits '{state}'.");

    private sealed partial class Gitea(HttpClient http, string repository, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        private string Issue(string externalId) => $"{repository}/issues/{Number(externalId)}";

        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{this.Issue(externalId)}/comments", new { body = text }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var isOpen = state is BacklogItemState.Open or BacklogItemState.InProgress;
            await this.SendAsync(HttpMethod.Patch, this.Issue(externalId), new { state = isOpen ? "open" : "closed" }, cancellationToken);
            string[] label = [BacklogItemStateMapping.InProgressLabel];
            await this.ChangeLabelsAsync(externalId, state == BacklogItemState.InProgress ? label : [], state == BacklogItemState.InProgress ? [] : label, cancellationToken);
        }

        public async Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken)
        {
            if (remove.Count > 0)
            {
                foreach (var label in (await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}/labels", null, cancellationToken)).AsArray()
                    .Where(l => remove.Contains((string?)l!["name"], StringComparer.OrdinalIgnoreCase)))
                {
                    await this.SendAsync(HttpMethod.Delete, $"{this.Issue(externalId)}/labels/{label!["id"]}", null, cancellationToken);
                }
            }

            if (add.Count > 0)
            {
                // A label the repository does not have is left out without a word, so it is made first.
                var known = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                for (var page = 1; ; page++)
                {
                    var labels = (await this.SendAsync(HttpMethod.Get, $"{repository}/labels?limit=50&page={page}", null, cancellationToken)).AsArray();
                    if (labels.Count == 0)
                    {
                        break;
                    }

                    foreach (var label in labels)
                    {
                        known.TryAdd((string)label!["name"]!, (long)label["id"]!);
                    }
                }

                var ids = new List<long>();
                foreach (var name in add)
                {
                    ids.Add(known.TryGetValue(name, out var id) ? id
                        : (long)(await this.SendAsync(HttpMethod.Post, $"{repository}/labels", new { name, color = "#8a8f98" }, cancellationToken))["id"]!);
                }

                await this.SendAsync(HttpMethod.Post, $"{this.Issue(externalId)}/labels", new { labels = ids }, cancellationToken);
            }
        }

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed partial class Linear(HttpClient http, string api, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        private const string Find = """
            query($id: String!) { issue(id: $id) { id sortOrder state { type } labels { nodes { id name } }
              team { id states { nodes { id type position } } labels(first: 250) { nodes { id name } } } } }
            """;

        public async Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            await this.ChangeAsync("commentCreate", "CommentCreateInput", new JsonObject { ["issueId"] = (await this.IssueAsync(externalId, cancellationToken))["id"]!.DeepClone(), ["body"] = text }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var issue = await this.IssueAsync(externalId, cancellationToken);
            if (LinearBacklogSource.StateOf((string?)issue["state"]?["type"]) == state)
            {
                return;
            }

            string[] types = state switch
            {
                BacklogItemState.InProgress => ["started"],
                BacklogItemState.Done => ["completed"],
                BacklogItemState.Closed => ["canceled"],
                _ => ["unstarted", "backlog"],
            };
            var fitting = types.SelectMany(t => issue["team"]!["states"]!["nodes"]!.AsArray().Where(s => (string?)s!["type"] == t).OrderBy(s => (double?)s!["position"] ?? 0))
                .FirstOrDefault() ?? throw NoStatus(state);
            await this.UpdateAsync(issue, new JsonObject { ["stateId"] = fitting["id"]!.DeepClone() }, cancellationToken);
        }

        public async Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken)
        {
            var issue = await this.IssueAsync(externalId, cancellationToken);
            static JsonNode? Named(JsonNode labels, string name) =>
                labels["nodes"]!.AsArray().FirstOrDefault(l => string.Equals((string?)l!["name"], name, StringComparison.OrdinalIgnoreCase))?["id"];
            var added = new JsonArray();
            foreach (var name in add)
            {
                added.Add((Named(issue["team"]!["labels"]!, name) ?? (await this.ChangeAsync(
                    "issueLabelCreate", "IssueLabelCreateInput", new JsonObject { ["name"] = name, ["teamId"] = issue["team"]!["id"]!.DeepClone() }, cancellationToken, "issueLabel { id }"))["issueLabel"]!["id"])!.DeepClone());
            }

            var removed = new JsonArray([.. remove.Select(name => Named(issue["labels"]!, name)).OfType<JsonNode>().Select(id => id.DeepClone())]);
            if (added.Count + removed.Count > 0)
            {
                await this.UpdateAsync(issue, new JsonObject { ["addedLabelIds"] = added, ["removedLabelIds"] = removed }, cancellationToken);
            }
        }

        public async Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken)
        {
            var issues = new List<JsonNode>();
            foreach (var id in externalIds)
            {
                issues.Add(await this.IssueAsync(id, cancellationToken));
            }

            // The places these tickets have are dealt out again, so the others keep theirs.
            var places = issues.Select(i => (double)i["sortOrder"]!).Order().ToList();
            for (var i = 0; i < issues.Count; i++)
            {
                if ((double)issues[i]["sortOrder"]! != places[i])
                {
                    await this.UpdateAsync(issues[i], new JsonObject { ["sortOrder"] = places[i] }, cancellationToken);
                }
            }

            return true;
        }

        private async Task<JsonNode> IssueAsync(string externalId, CancellationToken cancellationToken) =>
            (await this.AskAsync(Find, new JsonObject { ["id"] = externalId }, cancellationToken))["issue"] ?? throw new InvalidOperationException($"Linear does not know {externalId}.");

        private Task UpdateAsync(JsonNode issue, JsonObject input, CancellationToken cancellationToken) =>
            this.ChangeAsync("issueUpdate", "IssueUpdateInput", input, cancellationToken, id: (string)issue["id"]!);

        private async Task<JsonNode> ChangeAsync(string what, string type, JsonObject input, CancellationToken cancellationToken, string returns = "", string? id = null)
        {
            var (declared, passed) = id is null ? (string.Empty, string.Empty) : ("$id: String!, ", "id: $id, ");
            var variables = new JsonObject { ["input"] = input };
            if (id is not null)
            {
                variables["id"] = id;
            }

            var done = (await this.AskAsync($"mutation({declared}$input: {type}!) {{ {what}({passed}input: $input) {{ success {returns} }} }}", variables, cancellationToken))[what];
            return (bool?)done?["success"] == true ? done : throw new InvalidOperationException($"Linear did not do {what}.");
        }

        private async Task<JsonNode> AskAsync(string query, JsonObject variables, CancellationToken cancellationToken)
        {
            var answer = await this.SendAsync(HttpMethod.Post, api, new JsonObject { ["query"] = query, ["variables"] = variables }, cancellationToken);
            return answer["errors"] is JsonArray { Count: > 0 } errors ? throw new InvalidOperationException($"Linear refused: {errors[0]!["message"]}")
                : answer["data"] ?? throw new InvalidOperationException("Linear gave no data.");
        }
    }

    private sealed partial class YouTrack(HttpClient http, string api, string project, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{api}/issues/{Uri.EscapeDataString(externalId)}/comments", new { text }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var (field, statuses) = YouTrackBacklogSource.StateField(
                await this.SendAsync(HttpMethod.Get, $"{api}/admin/projects/{project}/customFields?{YouTrackBacklogSource.StateFields}", null, cancellationToken)) ?? throw NoStatus(state);
            await this.CommandAsync(externalId, $"{field} {(statuses.For(state) ?? throw NoStatus(state)).Name}", cancellationToken);
        }

        public async Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken)
        {
            var tags = $"{api}/issues/{Uri.EscapeDataString(externalId)}/tags";
            if (remove.Count > 0)
            {
                foreach (var tag in (await this.SendAsync(HttpMethod.Get, $"{tags}?fields=id,name&$top=100", null, cancellationToken)).AsArray()
                    .Where(t => remove.Contains((string?)t!["name"], StringComparer.OrdinalIgnoreCase)))
                {
                    await this.SendAsync(HttpMethod.Delete, $"{tags}/{tag!["id"]}", null, cancellationToken);
                }
            }

            foreach (var name in add)
            {
                var known = (await this.SendAsync(HttpMethod.Get, $"{api}/tags?fields=id,name&query={Uri.EscapeDataString(name)}&$top=100", null, cancellationToken)).AsArray()
                    .FirstOrDefault(t => string.Equals((string?)t!["name"], name, StringComparison.OrdinalIgnoreCase))
                    ?? await this.SendAsync(HttpMethod.Post, $"{api}/tags?fields=id", new { name }, cancellationToken);
                await this.SendAsync(HttpMethod.Post, tags, new { id = (string?)known["id"] }, cancellationToken);
            }
        }

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);

        /// <summary>A command follows the workflow of the project, where setting the field may not.</summary>
        private Task CommandAsync(string externalId, string query, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{api}/commands", new { query, issues = new[] { new { idReadable = externalId } } }, cancellationToken);
    }

    private sealed partial class OpenProject(HttpClient http, string api, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{api}/work_packages/{Number(externalId)}/activities", new { comment = new { raw = text } }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var status = OpenProjectBacklogSource.ReadStatuses(await this.SendAsync(HttpMethod.Get, $"{api}/statuses", null, cancellationToken)).For(state) ?? throw NoStatus(state);
            var ticket = $"{api}/work_packages/{Number(externalId)}";
            var version = (await this.SendAsync(HttpMethod.Get, ticket, null, cancellationToken))["lockVersion"];
            await this.SendAsync(HttpMethod.Patch, ticket, new { lockVersion = (int?)version, _links = new { status = new { href = status.Id } } }, cancellationToken);
        }

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken) => throw NoLabels();

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed partial class Redmine(HttpClient http, string server, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        private string Issue(string externalId) => $"{server}/issues/{Number(externalId)}.json";

        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Put, this.Issue(externalId), new { issue = new { notes = text } }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var status = RedmineBacklogSource.ReadStatuses(await this.SendAsync(HttpMethod.Get, $"{server}/issue_statuses.json", null, cancellationToken)).For(state) ?? throw NoStatus(state);
            await this.SendAsync(HttpMethod.Put, this.Issue(externalId), new { issue = new { status_id = int.Parse(status.Id, System.Globalization.CultureInfo.InvariantCulture) } }, cancellationToken);

            // Redmine says yes even when its workflow does not allow the step.
            var now = (await this.SendAsync(HttpMethod.Get, this.Issue(externalId), null, cancellationToken))["issue"]?["status"];
            if (now?["id"]?.ToString() != status.Id)
            {
                throw new InvalidOperationException($"Redmine left the ticket at '{now?["name"]}'; its workflow does not allow this account the step to '{status.Name}'.");
            }
        }

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken) => throw NoLabels();

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed partial class ServiceNow(HttpClient http, string table, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.ChangeAsync(externalId, _ => new { work_notes = text }, cancellationToken);

        public Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken) => this.ChangeAsync(externalId, kind => (kind, state) switch
        {
            // These two have states of their own, and a change is approved by people.
            ("problem" or "change_request", _) => throw new InvalidOperationException($"The states of '{kind}' are not changed from here."),
            (_, BacklogItemState.Open) => new { state = "1" },
            (_, BacklogItemState.InProgress) => new { state = "2" },
            ("incident", _) => new { state = "6", close_code = "Solution provided", close_notes = "Done with AgentFlowCode." },
            _ => (object)new { state = "3" },
        }, cancellationToken);

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken) => throw NoLabels();

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);

        private async Task ChangeAsync(string externalId, Func<string?, object> change, CancellationToken cancellationToken)
        {
            var record = (await this.SendAsync(
                HttpMethod.Get, $"{table}?sysparm_query={Uri.EscapeDataString($"number={externalId.Replace("^", string.Empty, StringComparison.Ordinal)}")}&sysparm_fields=sys_id,sys_class_name&sysparm_limit=1", null, cancellationToken))["result"]?.AsArray().FirstOrDefault()
                ?? throw new InvalidOperationException($"ServiceNow does not know {externalId}.");
            await this.SendAsync(HttpMethod.Patch, $"{table}/{record["sys_id"]}", change((string?)record["sys_class_name"]), cancellationToken);
        }
    }

    /// <summary>Tells another system what changed, in the words of its own ids.</summary>
    private sealed partial class Webhook(HttpClient http, string address, Guid backlogId, Action<System.Net.Http.Headers.HttpRequestHeaders> authorize) : Client(http, authorize), ITracker
    {
        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) => this.TellAsync(new { backlogId, @event = "comment", id = externalId, text }, cancellationToken);

        public Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken) =>
            this.TellAsync(new { backlogId, @event = "state", id = externalId, state = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(state.ToString()) }, cancellationToken);

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken) =>
            this.TellAsync(new { backlogId, @event = "labels", id = externalId, add, remove }, cancellationToken);

        public async Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken)
        {
            await this.TellAsync(new { backlogId, @event = "order", ids = externalIds }, cancellationToken);
            return true;
        }

        private Task TellAsync(object what, CancellationToken cancellationToken) => this.SendAsync(HttpMethod.Post, address, what, cancellationToken, readsAnswer: false);
    }

    private static InvalidOperationException NoLabels() => new("The tracker has no labels.");
}
