namespace AgentFlowCode.Infrastructure.Backlogs;

using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;

public sealed partial class Trackers
{
    /// <summary>Issues on a project board: each is changed in its repository, its state on the board as well (ADR 0071).</summary>
    private sealed class GitHubBoard(HttpClient http, ProjectBacklog backlog, GithubBoard board, string token)
        : Client(http, h => h.Authorization = token.Length == 0 ? null : new AuthenticationHeaderValue("Bearer", token)), ITracker
    {
        private readonly HttpClient http = http;

        public async Task<Ticket?> ReadAsync(string externalId, CancellationToken cancellationToken) =>
            await this.In(externalId).ReadAsync(externalId, cancellationToken) is not { } ticket ? null : ticket with
            {
                Key = GithubBoard.Within(externalId, ticket.Key),
                Links = [.. ticket.Links.Select(l => l with { Key = GithubBoard.Within(externalId, l.Key) })],
            };

        public Task<IReadOnlyList<TicketComment>> CommentsAsync(string externalId, CancellationToken cancellationToken) => this.In(externalId).CommentsAsync(externalId, cancellationToken);

        public Task CommentAsync(string externalId, string text, CancellationToken cancellationToken) => this.In(externalId).CommentAsync(externalId, text, cancellationToken);

        public Task ChangeLabelsAsync(string externalId, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove, CancellationToken cancellationToken) =>
            this.In(externalId).ChangeLabelsAsync(externalId, add, remove, cancellationToken);

        public Task<bool> OrderAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken) => Task.FromResult(false);

        public async Task SetStateAsync(string externalId, BacklogItemState state, CancellationToken cancellationToken)
        {
            var (owner, name, number) = Parts(externalId);
            var data = await this.AskAsync(
                $$"""
                query($login: String!, $number: Int!, $owner: String!, $name: String!, $issue: Int!) {
                  board: {{board.Owner}}(login: $login) { projectV2(number: $number) { id {{GithubBoard.StatusField}} } }
                  repository(owner: $owner, name: $name) { issue(number: $issue) { projectItems(first: 100) { nodes { id project { id }
                    fieldValueByName(name: "Status") { ... on ProjectV2ItemFieldSingleSelectValue { optionId } } } } } } }
                """,
                new { login = board.Login, number = board.Number, owner, name, issue = number }, cancellationToken);
            var project = data["board"]?["projectV2"];
            var item = (data["repository"]?["issue"]?["projectItems"]?["nodes"] as JsonArray ?? []).FirstOrDefault(i => (string?)i!["project"]?["id"] == (string?)project?["id"]);
            var statuses = GithubBoard.Statuses(project);
            if (project is null || item is null || statuses.For(state) is not { } fitting)
            {
                // No status says it: then the label does, as in a repository.
                await this.In(externalId).SetStateAsync(externalId, state, cancellationToken);
                return;
            }

            await this.In(externalId).OpenOrCloseAsync(externalId, state, cancellationToken);
            // "In review" is work too and stays: nobody wants the ticket moved back.
            if ((string?)item["fieldValueByName"]?["optionId"] is not { } now || !IsSame(statuses.StateOf(now), state))
            {
                await this.AskAsync(
                    "mutation($input: UpdateProjectV2ItemFieldValueInput!) { updateProjectV2ItemFieldValue(input: $input) { projectV2Item { id } } }",
                    new
                    {
                        input = new { projectId = (string?)project["id"], itemId = (string?)item["id"], fieldId = (string?)project["field"]!["id"], value = new { singleSelectOptionId = fitting.Id } },
                    },
                    cancellationToken);
            }
        }

        /// <summary>A board knows one end only.</summary>
        private static bool IsSame(BacklogItemState a, BacklogItemState b) => a == b || (a is BacklogItemState.Done or BacklogItemState.Closed && b is BacklogItemState.Done or BacklogItemState.Closed);

        private static (string Owner, string Repository, int Number) Parts(string externalId) =>
            GithubBoard.Issue(externalId) ?? throw new InvalidOperationException($"'{externalId}' names no issue; on a board it is owner/repository#number.");

        private GitHub In(string externalId) => Parts(externalId) is var (owner, name, _)
            ? new GitHub(this.http, $"{GithubBacklogSource.ApiBase(backlog)}repos/{owner}/{name}/issues", token) : throw NotSetUp();

        private async Task<JsonNode> AskAsync(string query, object variables, CancellationToken cancellationToken)
        {
            var answer = await this.SendAsync(HttpMethod.Post, GithubBoard.Api(backlog), new { query, variables }, cancellationToken);
            return answer["errors"] is JsonArray { Count: > 0 } errors
                ? throw new InvalidOperationException($"GitHub refused: {errors[0]!["message"]} {GithubBoard.NeededRight}")
                : answer["data"] ?? throw new InvalidOperationException("GitHub gave no answer.");
        }
    }
}
