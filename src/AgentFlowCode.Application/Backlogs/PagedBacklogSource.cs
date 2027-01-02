namespace AgentFlowCode.Application.Backlogs;

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Domain;

/// <summary>Reads the open tickets of a tracker page by page (ADR 0057); each tracker says how to ask and what an answer means.</summary>
public abstract class PagedBacklogSource(IHttpClientFactory clients) : IBacklogSource
{
    private const int MaxPages = 40;

    protected virtual int PageSize => 100;

    /// <summary>The address everything else starts with; null when the backlog is not set up.</summary>
    protected abstract string? Address(ProjectBacklog backlog);

    protected abstract HttpRequestMessage Ask(string address, ProjectBacklog backlog, int page, string? cursor);

    /// <summary>What has to be known to read a ticket, such as the statuses; null when there is no need.</summary>
    protected virtual string? StatusAddress(string address, ProjectBacklog backlog) => null;

    protected virtual IReadOnlyList<TrackerStatus> Statuses(JsonNode answer) => [];

    protected abstract IEnumerable<BacklogItem> Items(JsonNode answer, IReadOnlyList<TrackerStatus> statuses);

    /// <summary>Where the next page starts, at a tracker that says so.</summary>
    protected virtual (bool Known, string? Cursor) Next(JsonNode answer) => (false, null);

    public async Task<BacklogItemsResult> GetItemsAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        if (this.Address(backlog) is not { } address)
        {
            return new BacklogItemsResult(false, "misconfigured", []);
        }

        IReadOnlyList<TrackerStatus> statuses = [];
        if (this.StatusAddress(address, backlog) is { } ask)
        {
            var (answer, _, state) = await this.ReadAsync(new HttpRequestMessage(HttpMethod.Get, ask), backlog, cancellationToken);
            if (answer is null)
            {
                return new BacklogItemsResult(false, state, []);
            }

            statuses = this.Statuses(answer);
        }

        var items = new List<BacklogItem>();
        string? cursor = null;
        for (var page = 1; page <= MaxPages; page++)
        {
            var (answer, total, state) = await this.ReadAsync(this.Ask(address, backlog, page, cursor), backlog, cancellationToken);
            if (answer is null)
            {
                return new BacklogItemsResult(false, state, []);
            }

            List<BacklogItem> found;
            try
            {
                found = [.. this.Items(answer, statuses)];
                (var known, cursor) = this.Next(answer);
                items.AddRange(found);
                // A server may give fewer per page than asked for, so its own count decides where it has one.
                if (known ? cursor is null : total is { } all ? items.Count >= all : found.Count < this.PageSize)
                {
                    return new BacklogItemsResult(true, "connected", this.Of(backlog, items)) { IsComplete = true };
                }
            }
            catch (InvalidOperationException)
            {
                return new BacklogItemsResult(false, "unreadable", []); // Data, but not that of this tracker.
            }

            if (found.Count == 0 && cursor is null)
            {
                break; // Tickets this token may not see are counted, but not given.
            }
        }

        return new BacklogItemsResult(true, "connected", this.Of(backlog, items));
    }

    protected static string? Text(JsonNode? node) => node is null ? null : node.ToString() is { Length: > 0 } text ? text : null;

    protected static JsonArray List(JsonNode? node) => node as JsonArray ?? [];

    private List<BacklogItem> Of(ProjectBacklog backlog, List<BacklogItem> items)
    {
        items.ForEach(i => i.BacklogId = backlog.Id);
        return [.. items.DistinctBy(i => i.ExternalId)]; // One may slip to the next page while we read.
    }

    private async Task<(JsonNode? Answer, int? Total, string State)> ReadAsync(HttpRequestMessage request, ProjectBacklog backlog, CancellationToken cancellationToken)
    {
        using (request)
        {
            request.Headers.Accept.ParseAdd("application/json");
            if (TrackerToken.Of(backlog) is { } token)
            {
                TrackerToken.Authorize(backlog.SourceType, request.Headers, token);
            }

            try
            {
                using var response = await clients.CreateClient(TrackerToken.HttpClientName).SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return (null, null, $"http_{(int)response.StatusCode}");
                }

                var answer = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
                if (answer is JsonObject problem && problem["errors"] is JsonArray { Count: > 0 })
                {
                    return (null, null, "refused"); // GraphQL says no with HTTP 200.
                }

                var counted = response.Headers.TryGetValues("X-Total-Count", out var header) ? header.First() : Text((answer as JsonObject)?["total_count"] ?? (answer as JsonObject)?["total"]);
                return (answer, int.TryParse(counted, out var total) ? total : null, answer is null ? "unreadable" : "connected");
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
            {
                return (null, null, "unreachable"); // Also a sign-in page instead of data.
            }
        }
    }
}
