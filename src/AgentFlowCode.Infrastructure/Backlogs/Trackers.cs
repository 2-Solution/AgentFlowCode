namespace AgentFlowCode.Infrastructure.Backlogs;

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;

/// <summary>
/// Changes tickets at their trackers (ADR 0045, 0057). The
/// token comes from the environment variable the backlog names and goes to the
/// address of that backlog only.
/// </summary>
public sealed partial class Trackers(IHttpClientFactory httpClients) : ITrackers
{
    public ITracker For(ProjectBacklog backlog) => this.With(backlog, TrackerToken.Of(backlog)
        ?? throw new InvalidOperationException("Writing to the tracker needs a token: name its environment variable at the backlog, and set it."));

    public ITracker ForReading(ProjectBacklog backlog) => this.With(backlog, TrackerToken.Of(backlog) ?? string.Empty);

    private ITracker With(ProjectBacklog backlog, string token)
    {
        var http = httpClients.CreateClient(TrackerToken.HttpClientName);
        return backlog.SourceType switch
        {
            BacklogSourceType.GitHub when GithubBoard.Read(backlog.ProjectKey) is { } board => new GitHubBoard(http, backlog, board, token),
            BacklogSourceType.GitHub => new GitHub(http, $"{GithubBacklogSource.ApiBase(backlog)}repos/{backlog.ProjectKey!.Trim().Trim('/')}/issues", token),
            BacklogSourceType.GitLab => new GitLab(http, (GitLabBacklogSource.ProjectUrl(backlog) ?? throw NotSetUp()) + "/issues", token),
            BacklogSourceType.Jira => new Jira(http, (backlog.BaseUrl ?? throw NotSetUp()).Trim().TrimEnd('/') + "/rest", token),
            BacklogSourceType.AzureDevOps => new AzureDevOps(http, (AzureDevOpsBacklogSource.ProjectUrl(backlog) ?? throw NotSetUp()) + "_apis/wit", token),
            _ => More(http, backlog, token),
        };
    }

    private static InvalidOperationException NotSetUp() => new("The address or the project key of the backlog is missing.");

    private abstract class Client(HttpClient http, Action<HttpRequestHeaders> authorize)
    {
        protected async Task<JsonNode> SendAsync(HttpMethod method, string url, object? content, CancellationToken cancellationToken, string? type = null, bool readsAnswer = true, bool isOptional = false)
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = content is null ? null : JsonContent.Create(content, type is null ? null : new MediaTypeHeaderValue(type)),
            };
            request.Headers.Accept.ParseAdd("application/json");
            authorize(request.Headers);
            using var response = await http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                if (isOptional && response.StatusCode is (HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Forbidden))
                {
                    return new JsonObject();
                }

                throw new InvalidOperationException(
                    $"{request.RequestUri!.Host} answered {(int)response.StatusCode} to {method}: {(text.Length > 300 ? text[..300] : text)}");
            }

            try
            {
                return text.Length == 0 || !readsAnswer ? new JsonObject() : JsonNode.Parse(text) ?? new JsonObject();
            }
            catch (System.Text.Json.JsonException)
            {
                throw new InvalidOperationException($"{request.RequestUri!.Host} did not answer with data; is the token valid?");
            }
        }

        /// <summary>"#12" and "AB#12" name ticket 12.</summary>
        protected static int Number(string externalId) =>
            int.TryParse(externalId[(externalId.LastIndexOf('#') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? number : throw new InvalidOperationException($"'{externalId}' is no number of a ticket.");
    }

    private sealed partial class GitHub(HttpClient http, string issues, string token)
        : Client(http, h => h.Authorization = token.Length == 0 ? null : new AuthenticationHeaderValue("Bearer", token)), ITracker
    {
        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{issues}/{Number(externalId)}/comments", new { body = text }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            await this.OpenOrCloseAsync(externalId, state, cancellationToken);
            string[] label = [BacklogItemStateMapping.InProgressLabel];
            await this.ChangeLabelsAsync(
                externalId, state == BacklogItemState.InProgress ? label : [], state == BacklogItemState.InProgress ? [] : label, cancellationToken);
        }

        public Task OpenOrCloseAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken) => this.SendAsync(
            HttpMethod.Patch, $"{issues}/{Number(externalId)}", new { state = state is BacklogItemState.Open or BacklogItemState.InProgress ? "open" : "closed" }, cancellationToken);

        public async Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken)
        {
            var issue = $"{issues}/{Number(externalId)}";
            if (remove.Count > 0)
            {
                // Removing a label that is not there is an error at GitHub.
                var present = (await this.SendAsync(HttpMethod.Get, $"{issue}/labels?per_page=100", null, cancellationToken)).AsArray()
                    .Select(l => (string?)l!["name"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var label in remove.Where(present.Contains))
                {
                    await this.SendAsync(HttpMethod.Delete, $"{issue}/labels/{Uri.EscapeDataString(label)}", null, cancellationToken);
                }
            }

            if (add.Count > 0)
            {
                await this.SendAsync(HttpMethod.Post, $"{issue}/labels", new { labels = add }, cancellationToken);
            }
        }

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed partial class GitLab(HttpClient http, string issues, string token) : Client(http, h => { if (token.Length > 0) { h.Add("PRIVATE-TOKEN", token); } }), ITracker
    {
        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{issues}/{Number(externalId)}/notes", new { body = text }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var issue = $"{issues}/{Number(externalId)}";
            var isOpen = state is BacklogItemState.Open or BacklogItemState.InProgress;
            var change = new JsonObject { [state == BacklogItemState.InProgress ? "add_labels" : "remove_labels"] = BacklogItemStateMapping.InProgressLabel };
            if ((string?)(await this.SendAsync(HttpMethod.Get, issue, null, cancellationToken))["state"] != (isOpen ? "opened" : "closed"))
            {
                change["state_event"] = isOpen ? "reopen" : "close";
            }

            await this.SendAsync(HttpMethod.Put, issue, change, cancellationToken);
        }

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken) =>
            this.SendAsync(
                HttpMethod.Put, $"{issues}/{Number(externalId)}", new { add_labels = string.Join(',', add), remove_labels = string.Join(',', remove) }, cancellationToken);

        public async Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken)
        {
            long? before = null;
            foreach (var externalId in externalIds)
            {
                var issue = $"{issues}/{Number(externalId)}";
                var id = (long)(await this.SendAsync(HttpMethod.Get, issue, null, cancellationToken))["id"]!;
                if (before is { } previous)
                {
                    await this.SendAsync(HttpMethod.Put, $"{issue}/reorder", new { move_after_id = previous }, cancellationToken);
                }

                before = id;
            }

            return true;
        }
    }

    private sealed partial class Jira(HttpClient http, string rest, string token) : Client(http, h => h.Authorization = token.Length == 0 ? null : JiraBacklogSource.Authorization(token)), ITracker
    {
        private const int RankAtOnce = 50;

        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Post, $"{this.Issue(externalId)}/comment", new { body = text }, cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            static string? Category(JsonNode? status) => (string?)status?["statusCategory"]?["key"];
            var wanted = state switch { BacklogItemState.Open => "new", BacklogItemState.InProgress => "indeterminate", _ => "done" };
            var now = await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}?fields=status", null, cancellationToken);
            if (Category(now["fields"]?["status"]) == wanted)
            {
                return;
            }

            // The names of the statuses and the ways between them are free in Jira.
            var ways = (await this.SendAsync(HttpMethod.Get, $"{this.Issue(externalId)}/transitions", null, cancellationToken))["transitions"]?.AsArray() ?? [];
            var way = ways.FirstOrDefault(w => Category(w!["to"]) == wanted)
                ?? throw new InvalidOperationException($"Jira has no way from '{now["fields"]?["status"]?["name"]}' to a status that means '{state}'.");
            await this.SendAsync(HttpMethod.Post, $"{this.Issue(externalId)}/transitions", new { transition = new { id = (string?)way["id"] } }, cancellationToken);
        }

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken)
        {
            var labels = add.Select(l => new JsonObject { ["add"] = l }).Concat(remove.Select(l => new JsonObject { ["remove"] = l }));
            return this.SendAsync(HttpMethod.Put, this.Issue(externalId), new { update = new { labels } }, cancellationToken);
        }

        public async Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken)
        {
            var after = externalIds[0];
            foreach (var chunk in externalIds.Skip(1).Chunk(RankAtOnce))
            {
                await this.SendAsync(HttpMethod.Put, $"{rest}/agile/1.0/issue/rank", new { issues = chunk, rankAfterIssue = after }, cancellationToken);
                after = chunk[^1];
            }

            return true;
        }

        private string Issue(string key) => $"{rest}/api/2/issue/{Uri.EscapeDataString(key)}";
    }

    private sealed partial class AzureDevOps(HttpClient http, string api, string token)
        : Client(http, h => h.Authorization = token.Length == 0 ? null : AzureDevOpsBacklogSource.Authorization(token)), ITracker
    {
        private const string Version = "api-version=7.1";

        /// <summary>Scrum and Agile keep the order in different fields.</summary>
        private static readonly string[] OrderFields = ["Microsoft.VSTS.Common.BacklogPriority", "Microsoft.VSTS.Common.StackRank"];

        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) =>
            this.SetAsync(externalId, "System.History", WebUtility.HtmlEncode(text).Replace("\n", "<br>", StringComparison.Ordinal), cancellationToken);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var fields = await this.FieldsAsync(externalId, cancellationToken);
            var type = Uri.EscapeDataString((string?)fields["System.WorkItemType"] ?? string.Empty);
            var states = (await this.SendAsync(HttpMethod.Get, $"{api}/workitemtypes/{type}/states?{Version}", null, cancellationToken))["value"]?.AsArray() ?? [];
            var wanted = state switch { BacklogItemState.Open => "Proposed", BacklogItemState.InProgress => "InProgress", _ => "Completed" };
            string? CategoryOf(string? name) => (string?)states.FirstOrDefault(s => (string?)s!["name"] == name)?["category"];
            if (CategoryOf((string?)fields["System.State"]) == wanted)
            {
                return;
            }

            var found = (string?)states.FirstOrDefault(s => (string?)s!["category"] == wanted)?["name"]
                ?? throw new InvalidOperationException($"Azure DevOps has no state of the category '{wanted}' for {externalId}.");
            await this.SetAsync(externalId, "System.State", found, cancellationToken);
        }

        public async Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken)
        {
            var tags = AzureDevOpsBacklogSource.SplitTags((string?)(await this.FieldsAsync(externalId, cancellationToken))["System.Tags"]);
            await this.SetAsync(
                externalId, "System.Tags",
                string.Join("; ", tags.Except(remove, StringComparer.OrdinalIgnoreCase).Union(add, StringComparer.OrdinalIgnoreCase)), cancellationToken);
        }

        public async Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken)
        {
            var found = new List<(string Id, string Field, double Value)>();
            foreach (var id in externalIds)
            {
                var fields = await this.FieldsAsync(id, cancellationToken);
                if (OrderFields.FirstOrDefault(f => fields[f] is not null) is { } field)
                {
                    found.Add((id, field, (double)fields[field]!));
                }
            }

            // The places these tickets have are dealt out again, so the others keep theirs.
            var places = found.Select(f => f.Value).Distinct().Order().ToList();
            if (found.Count < externalIds.Count || places.Count < found.Count)
            {
                throw new InvalidOperationException("Some tickets have no place in the backlog of Azure DevOps yet; move them there once.");
            }

            for (var i = 0; i < found.Count; i++)
            {
                if (found[i].Value != places[i])
                {
                    await this.SetAsync(found[i].Id, found[i].Field, places[i], cancellationToken);
                }
            }

            return true;
        }

        private async Task<JsonObject> FieldsAsync(string externalId, CancellationToken cancellationToken) =>
            (await this.SendAsync(HttpMethod.Get, $"{api}/workitems/{Number(externalId)}?{Version}", null, cancellationToken))["fields"]?.AsObject() ?? [];

        private Task SetAsync(string externalId, string field, object value, CancellationToken cancellationToken) =>
            this.SendAsync(
                HttpMethod.Patch, $"{api}/workitems/{Number(externalId)}?{Version}",
                new[] { new { op = "add", path = "/fields/" + field, value } }, cancellationToken, "application/json-patch+json");
    }
}
