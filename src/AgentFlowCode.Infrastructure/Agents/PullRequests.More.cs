namespace AgentFlowCode.Infrastructure.Agents;

using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;

/// <summary>Gitea, Forgejo and both kinds of Bitbucket (ADR 0057).</summary>
public sealed partial class PullRequests
{
    /// <summary>Gitea and Forgejo; they differ only in how a pipeline is started.</summary>
    private sealed partial class GiteaHost(HttpClient http, string server, string path, string token) : CodeHost(http, $"{server}/{path}.git", "oauth2", token)
    {
        private readonly string api = $"{server}/api/v1/repos/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}";

        protected override void Authorize(HttpRequestHeaders headers) => headers.Authorization = new AuthenticationHeaderValue("Bearer", this.Token);

        public override async Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken)
        {
            JsonNode? pull = null;
            for (var page = 1; pull is null; page++)
            {
                var open = (await this.SendAsync(HttpMethod.Get, $"{this.api}/pulls?state=open&limit=50&page={page}", null, cancellationToken)).AsArray();
                pull = open.FirstOrDefault(p => Text(p!["head"]?["ref"]) == branch && Text(p["base"]?["ref"]) == baseBranch && Text(p["head"]?["repo_id"]) == Text(p["base"]?["repo_id"]));
                if (open.Count == 0)
                {
                    break;
                }
            }

            pull ??= await this.SendAsync(HttpMethod.Post, $"{this.api}/pulls", new { title, body, head = branch, @base = baseBranch }, cancellationToken);
            return new PullRequest(Text(pull["number"]), Text(pull["html_url"]));
        }

        public override async Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var status = await this.SendAsync(HttpMethod.Get, $"{this.api}/commits/{commit}/status?limit=50", null, cancellationToken);
            return Summarize([.. (status["statuses"] as JsonArray ?? []).Select(s => (Text(s!["context"]), Text(s["status"]) switch
            {
                "success" or "skipped" => CheckState.Passed,
                "pending" => CheckState.Pending,
                _ => CheckState.Failed,
            }))]);
        }

        public override async Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var pull = $"{this.api}/pulls/{pullRequest.Id}";
            var state = await this.SendAsync(HttpMethod.Get, pull, null, cancellationToken);
            if (Text(state["state"]) == "closed")
            {
                return Over(Text(state["merged"]) == "true");
            }

            var reviews = new List<JsonNode>();
            for (var page = 1; ; page++)
            {
                var found = (await this.SendAsync(HttpMethod.Get, $"{pull}/reviews?limit=50&page={page}", null, cancellationToken)).AsArray();
                reviews.AddRange(found.Select(r => r!));
                if (found.Count == 0)
                {
                    break;
                }
            }

            // The last word of each person about exactly this commit.
            List<string> against = [], approved = [];
            var comments = new List<ReviewComment>();
            foreach (var review in reviews.Where(r => Text(r["commit_id"]) == commit && Text(r["state"]) is "APPROVED" or "REQUEST_CHANGES" && Text(r["user"]?["login"]).Length > 0)
                .GroupBy(r => Text(r["user"]!["login"])).Select(g => g.Last()).Where(r => Text(r["dismissed"]) != "true"))
            {
                // Anyone can review in a public repository.
                var person = Text(review["user"]!["login"]);
                var access = await this.SendAsync(HttpMethod.Get, $"{this.api}/collaborators/{Uri.EscapeDataString(person)}/permission", null, cancellationToken);
                if (Text(access["permission"]) is not ("owner" or "admin" or "write"))
                {
                    continue;
                }

                if (Text(review["state"]) == "APPROVED")
                {
                    approved.Add(person);
                    continue;
                }

                against.Add(person);
                var body = Text(review["body"]);
                comments.Add(new ReviewComment($"r{Text(review["id"])}", person, null, body.Length > 0 ? body : "asked for changes."));
                comments.AddRange((await this.SendAsync(HttpMethod.Get, $"{pull}/reviews/{Text(review["id"])}/comments", null, cancellationToken)).AsArray()
                    .Select(c => new ReviewComment(Text(c!["id"]), person, Place(Text(c["path"]), Text(c["position"])), Text(c["body"]))));
            }

            return Review(against, comments, approved);
        }

        protected override async Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var style = Text((await this.SendAsync(HttpMethod.Get, this.api, null, cancellationToken))["default_merge_style"]);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await this.SendAsync(HttpMethod.Post, $"{this.api}/pulls/{pullRequest.Id}/merge", new { Do = style.Length > 0 ? style : "merge", head_commit_id = commit }, cancellationToken);
                    return;
                }
                catch (InvalidOperationException e) when (attempt < 10 && e.Message.Contains("try again", StringComparison.OrdinalIgnoreCase))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken); // It still looks for conflicts.
                }
            }
        }

        public override async Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
        {
            // Gitea is asked for the run in the address, Forgejo in the body.
            var run = await this.SendAsync(
                HttpMethod.Post, $"{this.api}/actions/workflows/{Uri.EscapeDataString(pipeline)}/dispatches?return_run_details=true",
                new { @ref = branch, inputs, return_run_info = true }, cancellationToken);
            return Text(run["workflow_run_id"]) is { Length: > 0 } id ? new PipelineRun(id, Text(run["html_url"]))
                : Text(run["id"]) is { Length: > 0 } other ? new PipelineRun(other, $"{server}/{path}/actions/runs/{Text(run["run_number"])}")
                : throw new InvalidOperationException("The server started the pipeline but does not say which run it is; it needs a newer version.");
        }

        public override async Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken)
        {
            var state = await this.SendAsync(HttpMethod.Get, $"{this.api}/actions/runs/{run.Id}", null, cancellationToken);
            return (Text(state["conclusion"]) is { Length: > 0 } conclusion ? conclusion : Text(state["status"])) switch
            {
                "success" => CheckState.Passed,
                "failure" or "cancelled" or "skipped" or "timed_out" => CheckState.Failed,
                _ => CheckState.Pending,
            };
        }
    }

    private sealed partial class BitbucketHost(HttpClient http, string path, string token) : CodeHost(http, $"https://bitbucket.org/{path}.git", "x-token-auth", token)
    {
        private readonly string api = $"https://api.bitbucket.org/2.0/repositories/{path}";

        protected override void Authorize(HttpRequestHeaders headers) => headers.Authorization = new AuthenticationHeaderValue("Bearer", this.Token);

        public override async Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken)
        {
            var query = Uri.EscapeDataString($"state=\"OPEN\" AND source.branch.name=\"{branch}\" AND destination.branch.name=\"{baseBranch}\"");
            var pull = (await this.SendAsync(HttpMethod.Get, $"{this.api}/pullrequests?q={query}", null, cancellationToken))["values"]?.AsArray().FirstOrDefault()
                ?? await this.SendAsync(
                    HttpMethod.Post, $"{this.api}/pullrequests",
                    new { title, description = body, source = new { branch = new { name = branch } }, destination = new { branch = new { name = baseBranch } } }, cancellationToken);
            return new PullRequest(Text(pull["id"]), Text(pull["links"]?["html"]?["href"]));
        }

        public override async Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            Summarize([.. (await this.AllAsync($"{this.api}/commit/{commit}/statuses?pagelen=100", cancellationToken))
                .Select(s => (Text(s["name"]) is { Length: > 0 } name ? name : Text(s["key"]), BuildState(Text(s["state"]))))]);

        public override async Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var pull = $"{this.api}/pullrequests/{pullRequest.Id}";
            var state = await this.SendAsync(HttpMethod.Get, pull, null, cancellationToken);
            if (Text(state["state"]) != "OPEN")
            {
                return Over(Text(state["state"]) == "MERGED");
            }

            // Anyone may comment in a public repository; only who was asked to review counts.
            var people = (state["participants"] as JsonArray ?? []).Where(p => Text(p!["role"]) == "REVIEWER")
                .Select(p => (Id: Text(p!["user"]?["uuid"]), Name: Text(p["user"]?["display_name"]), State: Text(p["state"]))).ToList();
            var against = people.Where(p => p.State == "changes_requested").ToList();
            if (against.Count > 0)
            {
                var comments = (await this.AllAsync($"{pull}/comments?pagelen=100", cancellationToken))
                    .Where(c => Text(c["deleted"]) != "true" && c["resolution"] is null && against.Exists(p => p.Id == Text(c["user"]?["uuid"])))
                    .Select(c => new ReviewComment(Text(c["id"]), Text(c["user"]!["display_name"]), Place(Text(c["inline"]?["path"]), Text(c["inline"]?["to"] ?? c["inline"]?["from"])), Text(c["content"]?["raw"]))).ToList();
                comments.AddRange(against.Where(p => comments.All(c => c.Author != p.Name)).Select(p => new ReviewComment($"by-{p.Id}", p.Name, null, "asked for changes.")));
                return Review([.. against.Select(p => p.Name)], comments, []);
            }

            // An approval stays at a new commit unless the repository resets it, so
            // only one given after this commit arrived counts.
            var activity = await this.AllAsync($"{pull}/activity?pagelen=50", cancellationToken);
            var since = activity.Where(a => Text(a["update"]?["source"]?["commit"]?["hash"]) is { Length: > 0 } hash && commit.StartsWith(hash, StringComparison.Ordinal))
                .Select(a => Time(a["update"]!["date"])).Min();
            return Review([], [], [.. people.Where(p => p.State == "approved" && since is not null
                && activity.Exists(a => Text(a["approval"]?["user"]?["uuid"]) == p.Id && Time(a["approval"]!["date"]) >= since)).Select(p => p.Name)]);
        }

        protected override async Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            // Bitbucket takes no commit with the merge, so it is compared right before.
            var pull = $"{this.api}/pullrequests/{pullRequest.Id}";
            var head = Text((await this.SendAsync(HttpMethod.Get, pull, null, cancellationToken))["source"]?["commit"]?["hash"]);
            if (head.Length == 0 || !commit.StartsWith(head, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The pull request no longer stands at the checked commit.");
            }

            await this.SendAsync(HttpMethod.Post, $"{pull}/merge", new { type = "pullrequest" }, cancellationToken);
            for (var attempt = 0; attempt < 30; attempt++)
            {
                if (Text((await this.SendAsync(HttpMethod.Get, pull, null, cancellationToken))["state"]) == "MERGED")
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken); // A large merge goes on after the answer.
            }

            throw new InvalidOperationException("Bitbucket did not finish the merge within a minute.");
        }

        public override async Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
        {
            var run = await this.SendAsync(
                HttpMethod.Post, $"{this.api}/pipelines/",
                new
                {
                    target = new { type = "pipeline_ref_target", ref_type = "branch", ref_name = branch, selector = new { type = "custom", pattern = pipeline } },
                    variables = inputs.Select(i => new { key = "AGENTFLOW_" + i.Key.ToUpperInvariant(), value = i.Value }),
                }, cancellationToken);
            return new PipelineRun(Text(run["uuid"]), $"https://bitbucket.org/{path}/pipelines/results/{Text(run["build_number"])}");
        }

        public override async Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken)
        {
            var state = (await this.SendAsync(HttpMethod.Get, $"{this.api}/pipelines/{Uri.EscapeDataString(run.Id)}", null, cancellationToken))["state"];
            return Text(state?["name"]) != "COMPLETED" ? CheckState.Pending : Text(state!["result"]?["name"]) == "SUCCESSFUL" ? CheckState.Passed : CheckState.Failed;
        }

        private async Task<List<JsonNode>> AllAsync(string url, CancellationToken cancellationToken)
        {
            var all = new List<JsonNode>();
            for (var next = url; next.Length > 0;)
            {
                var page = await this.SendAsync(HttpMethod.Get, next, null, cancellationToken);
                all.AddRange((page["values"] as JsonArray ?? []).Select(v => v!));
                next = Text(page["next"]);
                if (next.Length > 0 && !next.StartsWith("https://api.bitbucket.org/", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Bitbucket names a next page at another address.");
                }
            }

            return all;
        }
    }

    /// <summary>Bitbucket on an own server.</summary>
    private sealed partial class BitbucketServerHost : CodeHost
    {
        private readonly string server;
        private readonly string repository;

        public BitbucketServerHost(HttpClient http, string server, string path, string token) : this(http, server, Address(path), token)
        {
        }

        private BitbucketServerHost(HttpClient http, string server, (string Project, string Repository) address, string token)
            : base(http, $"{server}/scm/{address.Project}/{address.Repository}.git", null, token)
        {
            this.server = server;
            this.repository = $"{server}/rest/api/latest/projects/{address.Project}/repos/{address.Repository}";
        }

        protected override void Authorize(HttpRequestHeaders headers) => headers.Authorization = new AuthenticationHeaderValue("Bearer", this.Token);

        public override async Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken)
        {
            string source = $"refs/heads/{branch}", target = $"refs/heads/{baseBranch}";
            var pull = (await this.AllAsync($"{this.repository}/pull-requests?state=OPEN&direction=OUTGOING&at={Uri.EscapeDataString(source)}", cancellationToken))
                .Find(p => Text(p["fromRef"]?["id"]) == source && Text(p["toRef"]?["id"]) == target)
                ?? await this.SendAsync(
                    HttpMethod.Post, $"{this.repository}/pull-requests", new { title, description = body, fromRef = new { id = source }, toRef = new { id = target } }, cancellationToken);
            return new PullRequest(Text(pull["id"]), Text((pull["links"]?["self"] as JsonArray)?.FirstOrDefault()?["href"]));
        }

        public override async Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            Summarize([.. (await this.AllAsync($"{this.server}/rest/build-status/latest/commits/{commit}", cancellationToken))
                .Select(s => (Text(s["name"]) is { Length: > 0 } name ? name : Text(s["key"]), BuildState(Text(s["state"]))))]);

        public override async Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var path = $"{this.repository}/pull-requests/{pullRequest.Id}";
            var pull = await this.SendAsync(HttpMethod.Get, path, null, cancellationToken);
            if (Text(pull["state"]) != "OPEN")
            {
                return Over(Text(pull["state"]) == "MERGED");
            }

            var people = (pull["reviewers"] as JsonArray ?? []).Select(r => (Name: Text(r!["user"]?["name"]), State: Text(r["status"]), Commit: Text(r["lastReviewedCommit"]))).ToList();
            var against = people.Where(p => p.State == "NEEDS_WORK").Select(p => p.Name).ToList();
            if (against.Count == 0)
            {
                return Review([], [], [.. people.Where(p => p.State == "APPROVED" && p.Commit == commit).Select(p => p.Name)]);
            }

            var comments = (await this.AllAsync($"{path}/activities", cancellationToken))
                .Where(a => Text(a["action"]) == "COMMENTED" && Text(a["commentAction"]) == "ADDED" && Text(a["comment"]?["state"]) != "RESOLVED" && against.Contains(Text(a["comment"]?["author"]?["name"])))
                .Select(a => new ReviewComment(Text(a["comment"]!["id"]), Text(a["comment"]!["author"]!["name"]), Place(Text(a["commentAnchor"]?["path"]), Text(a["commentAnchor"]?["line"])), Text(a["comment"]!["text"]))).ToList();
            comments.AddRange(against.Where(p => comments.All(c => c.Author != p)).Select(p => new ReviewComment($"by-{p}", p, null, "asked for changes.")));
            return Review(against, comments, []);
        }

        protected override async Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var path = $"{this.repository}/pull-requests/{pullRequest.Id}";
            var pull = await this.SendAsync(HttpMethod.Get, path, null, cancellationToken);
            if (Text(pull["fromRef"]?["latestCommit"]) != commit)
            {
                throw new InvalidOperationException("The pull request no longer stands at the checked commit.");
            }

            // With the version a commit that arrives in between stops the merge.
            await this.SendAsync(HttpMethod.Post, $"{path}/merge?version={Text(pull["version"])}", new { }, cancellationToken);
        }

        public override Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Bitbucket Data Center has no pipelines of its own; reach the stage another way.");

        public override Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Bitbucket Data Center has no pipelines of its own.");

        private async Task<List<JsonNode>> AllAsync(string url, CancellationToken cancellationToken)
        {
            var all = new List<JsonNode>();
            for (var start = "0"; start.Length > 0;)
            {
                var page = await this.SendAsync(HttpMethod.Get, $"{url}{(url.Contains('?') ? '&' : '?')}limit=100&start={start}", null, cancellationToken);
                all.AddRange((page["values"] as JsonArray ?? []).Select(v => v!));
                start = Text(page["isLastPage"]) == "false" ? Text(page["nextPageStart"]) : string.Empty;
            }

            return all;
        }

        /// <summary>"scm/project/repository" (https) or "project/repository" (ssh).</summary>
        private static (string Project, string Repository) Address(string path) => path.Split('/').Select(Uri.EscapeDataString).ToArray() switch
        {
            ["scm", var project, var repository] => (project, repository),
            [var project, var repository] => (project, repository),
            _ => throw new InvalidOperationException("The remote 'origin' is not a Bitbucket repository address."),
        };
    }

    private static CheckState BuildState(string state) => state switch
    {
        "SUCCESSFUL" => CheckState.Passed,
        "INPROGRESS" => CheckState.Pending,
        _ => CheckState.Failed,
    };
}
