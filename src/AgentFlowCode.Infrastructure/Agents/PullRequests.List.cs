namespace AgentFlowCode.Infrastructure.Agents;

using System.Globalization;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;

/// <summary>The lists of pull requests (ADR 0061): all open ones up to a page, and the last ones that were closed.</summary>
public sealed partial class PullRequests
{
    private const int Lately = 20;

    public async Task<IReadOnlyList<PullRequestInfo>?> ListAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        var found = await (await this.HostAsync(repository, cancellationToken, toRead: true)).ListAsync(cancellationToken);
        return found is null ? null : [.. found.DistinctBy(p => p.Id).OrderBy(p => p.State != PullRequestState.Open).ThenByDescending(p => p.Changed)];
    }

    public async Task<PullRequestView> LookAsync(RunRepository repository, PullRequestInfo pullRequest, CancellationToken cancellationToken)
    {
        var host = await this.HostAsync(repository, cancellationToken, toRead: true);
        var target = new PullRequest(pullRequest.Id, pullRequest.Url);
        var conflicts = pullRequest.HasConflicts ?? await host.HasConflictsAsync(target, cancellationToken);
        return new PullRequestView(
            pullRequest with { HasConflicts = conflicts },
            await TryAsync(() => host.ChecksAsync(target, pullRequest.Commit, cancellationToken)),
            await TryAsync(() => host.ReviewAsync(target, pullRequest.Commit, cancellationToken)));

        // A token may be allowed to see the one and not the other.
        static async Task<T?> TryAsync<T>(Func<Task<T>> read) where T : class
        {
            try
            {
                return await read();
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    private abstract partial class CodeHost
    {
        public abstract Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken);

        public virtual Task<bool?> HasConflictsAsync(PullRequest pullRequest, CancellationToken cancellationToken) => Task.FromResult<bool?>(null);

        /// <summary>One list after the other; hosts give open and closed ones apart.</summary>
        protected async Task<IReadOnlyList<PullRequestInfo>?> ReadAsync(string[] addresses, Func<JsonNode, JsonNode?> list, Func<JsonNode, PullRequestInfo> read, CancellationToken cancellationToken)
        {
            var all = new List<PullRequestInfo>();
            foreach (var address in addresses)
            {
                all.AddRange((list(await this.SendAsync(HttpMethod.Get, address, null, cancellationToken)) as JsonArray ?? []).Select(p => read(p!)));
            }

            return all;
        }

        protected static PullRequestState State(bool isOpen, bool isMerged) => isOpen ? PullRequestState.Open : isMerged ? PullRequestState.Merged : PullRequestState.Closed;

        protected static string Branch(JsonNode? reference) => Text(reference) is var name && name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name["refs/heads/".Length..] : Text(reference);
    }

    private sealed partial class PlainHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PullRequestInfo>?>(null);
    }

    private sealed partial class GitHubHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => this.ReadAsync(
            [$"{this.api}/pulls?state=open&per_page=100", $"{this.api}/pulls?state=closed&sort=updated&direction=desc&per_page={Lately}"], a => a,
            p => new PullRequestInfo(
                Text(p["number"]), Text(p["title"]), Text(p["html_url"]), Text(p["user"]?["login"]),
                Text(p["head"]?["repo"]?["full_name"]) == Text(p["base"]?["repo"]?["full_name"]) ? Text(p["head"]?["ref"]) : Text(p["head"]?["label"]),
                Text(p["base"]?["ref"]), Text(p["head"]?["sha"]), State(Text(p["state"]) == "open", Text(p["merged_at"]).Length > 0), Text(p["draft"]) == "true", Time(p["updated_at"])),
            cancellationToken);

        public override async Task<bool?> HasConflictsAsync(PullRequest pullRequest, CancellationToken cancellationToken) =>
            Text((await this.SendAsync(HttpMethod.Get, $"{this.api}/pulls/{pullRequest.Id}", null, cancellationToken))["mergeable"]) switch { "true" => false, "false" => true, _ => null };
    }

    private sealed partial class GitLabHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => this.ReadAsync(
            [
                $"{this.api}/merge_requests?state=opened&per_page=100", $"{this.api}/merge_requests?state=merged&order_by=updated_at&per_page={Lately}",
                $"{this.api}/merge_requests?state=closed&order_by=updated_at&per_page={Lately}",
            ], a => a,
            p => new PullRequestInfo(
                Text(p["iid"]), Text(p["title"]), Text(p["web_url"]), Text(p["author"]?["username"]), Text(p["source_branch"]), Text(p["target_branch"]), Text(p["sha"]),
                State(Text(p["state"]) is "opened" or "locked", Text(p["state"]) == "merged"), Text(p["draft"]) == "true", Time(p["updated_at"])) { HasConflicts = Text(p["has_conflicts"]) == "true" },
            cancellationToken);
    }

    private sealed partial class AzureDevOpsHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => this.ReadAsync(
            [.. new[] { ("active", 100), ("completed", Lately), ("abandoned", Lately) }.Select(s => $"{this.repository}/pullrequests?searchCriteria.status={s.Item1}&$top={s.Item2}&{Version}")], a => a["value"],
            p => new PullRequestInfo(
                Text(p["pullRequestId"]), Text(p["title"]), $"{this.webUrl}/pullrequest/{Text(p["pullRequestId"])}", Text(p["createdBy"]?["displayName"]), Branch(p["sourceRefName"]), Branch(p["targetRefName"]),
                Text(p["lastMergeSourceCommit"]?["commitId"]), State(Text(p["status"]) == "active", Text(p["status"]) == "completed"), Text(p["isDraft"]) == "true",
                Time(p["closedDate"]) ?? Time(p["creationDate"])) { HasConflicts = Text(p["mergeStatus"]) == "conflicts" },
            cancellationToken);
    }

    private sealed partial class GiteaHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => this.ReadAsync(
            [$"{this.api}/pulls?state=open&limit=50", $"{this.api}/pulls?state=closed&sort=recentupdate&limit={Lately}"], a => a,
            p => new PullRequestInfo(
                Text(p["number"]), Text(p["title"]), Text(p["html_url"]), Text(p["user"]?["login"]), Text(p["head"]?["label"]) is { Length: > 0 } label ? label : Text(p["head"]?["ref"]), Text(p["base"]?["ref"]),
                Text(p["head"]?["sha"]), State(Text(p["state"]) == "open", Text(p["merged"]) == "true"), Text(p["draft"]) == "true", Time(p["updated_at"])),
            cancellationToken);
    }

    private sealed partial class BitbucketHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => this.ReadAsync(
            [
                $"{this.api}/pullrequests?state=OPEN&pagelen=50", $"{this.api}/pullrequests?state=MERGED&sort=-updated_on&pagelen={Lately}",
                $"{this.api}/pullrequests?state=DECLINED&sort=-updated_on&pagelen={Lately}",
            ], a => a["values"],
            p => new PullRequestInfo(
                Text(p["id"]), Text(p["title"]), Text(p["links"]?["html"]?["href"]), Text(p["author"]?["display_name"]), Text(p["source"]?["branch"]?["name"]), Text(p["destination"]?["branch"]?["name"]),
                Text(p["source"]?["commit"]?["hash"]), State(Text(p["state"]) == "OPEN", Text(p["state"]) == "MERGED"), Text(p["draft"]) == "true", Time(p["updated_on"])),
            cancellationToken);
    }

    private sealed partial class BitbucketServerHost
    {
        public override Task<IReadOnlyList<PullRequestInfo>?> ListAsync(CancellationToken cancellationToken) => this.ReadAsync(
            [.. new[] { ("OPEN", 100), ("MERGED", Lately), ("DECLINED", Lately) }.Select(s => $"{this.repository}/pull-requests?state={s.Item1}&limit={s.Item2}")], a => a["values"],
            p => new PullRequestInfo(
                Text(p["id"]), Text(p["title"]), Text((p["links"]?["self"] as JsonArray)?.FirstOrDefault()?["href"]), Text(p["author"]?["user"]?["displayName"]), Text(p["fromRef"]?["displayId"]), Text(p["toRef"]?["displayId"]),
                Text(p["fromRef"]?["latestCommit"]), State(Text(p["state"]) == "OPEN", Text(p["state"]) == "MERGED"), Text(p["draft"]) == "true",
                long.TryParse(Text(p["updatedDate"]), CultureInfo.InvariantCulture, out var at) ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null),
            cancellationToken);
    }
}
