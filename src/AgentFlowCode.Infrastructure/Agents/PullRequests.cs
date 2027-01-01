namespace AgentFlowCode.Infrastructure.Agents;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Options;

/// <summary>Code hosts of pull requests (configuration section "PullRequests").</summary>
public sealed class PullRequestOptions
{
    public const string SectionName = "PullRequests";

    /// <summary>Own servers without a connection: host name to "github", "gitlab", "azuredevops", "bitbucket" or "gitea". The public ones are known.</summary>
    public Dictionary<string, string> Hosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Pull requests at GitHub, GitLab, Azure DevOps, Bitbucket and Gitea (ADR 0035, 0057). The host
/// follows from the remote "origin" of the repository, the token from the
/// environment variable its settings name. The token goes to that host only,
/// and never onto a command line.
/// </summary>
public sealed partial class PullRequests(IHttpClientFactory httpClients, IOptions<PullRequestOptions> options, IConnectionStore connections) : IPullRequests, IPipelines
{
    public const string HttpClientName = "PullRequests";

    public async Task<PullRequest> OpenAsync(
        RunRepository repository, RunWorktree worktree, string title, string body, CancellationToken cancellationToken)
    {
        var host = await this.HostAsync(repository, cancellationToken);
        await CodingAgents.GitAsync(
            worktree, host.GitSecrets(), cancellationToken,
            "-c", "core.hooksPath=/dev/null", "-c", "credential.helper=", "push", "--no-verify", host.PushUrl, $"HEAD:refs/heads/{worktree.Branch}");
        return await host.OpenAsync(worktree.Branch, worktree.BaseBranch, title, body, cancellationToken);
    }

    public async Task<CheckReport> ChecksAsync(
        RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
        await (await this.HostAsync(repository, cancellationToken)).ChecksAsync(pullRequest, commit, cancellationToken);

    public async Task<ReviewReport> ReviewAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
        await (await this.HostAsync(repository, cancellationToken)).ReviewAsync(pullRequest, commit, cancellationToken);

    public async Task MergeAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
        await (await this.HostAsync(repository, cancellationToken)).MergeAsync(pullRequest, commit, cancellationToken);

    public async Task<PipelineRun> StartAsync(
        RunRepository repository, string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken) =>
        await (await this.HostAsync(repository, cancellationToken)).StartAsync(pipeline, branch, inputs, cancellationToken);

    public async Task<CheckState> StateAsync(RunRepository repository, PipelineRun run, CancellationToken cancellationToken) =>
        await (await this.HostAsync(repository, cancellationToken)).StateAsync(run, cancellationToken);

    private async Task<CodeHost> HostAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        // The configured address, not one rewritten by the user's git settings.
        var remote = (await CodingAgents.GitAsync(repository.Repository, cancellationToken, "config", "--local", "--get", "remote.origin.url")).Trim();
        var (name, path) = ParseRemote(remote)
            ?? throw NoCodeHost();

        // An own server is known from its connection, with its exact address.
        var server = (await connections.ListAsync(cancellationToken)).FirstOrDefault(c => c.Address is not null && string.Equals(c.Host, name.Split(':')[0], StringComparison.OrdinalIgnoreCase)
            && c.Kind is ConnectionKind.GitHub or ConnectionKind.GitLab or ConnectionKind.AzureDevOps or ConnectionKind.Bitbucket or ConnectionKind.Gitea);
        var address = server?.Address!.TrimEnd('/') ?? $"https://{name}";
        if (remote.StartsWith("http:", StringComparison.OrdinalIgnoreCase) && !address.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
        {
            throw NoCodeHost(); // Without encryption only where somebody set the server up like that.
        }

        var below = new Uri(address).AbsolutePath.Trim('/');
        path = below.Length > 0 && path.StartsWith(below + "/", StringComparison.OrdinalIgnoreCase) ? path[(below.Length + 1)..] : path;
        var kind = name.ToLowerInvariant() switch
        {
            "github.com" => "github",
            "gitlab.com" => "gitlab",
            "dev.azure.com" or "ssh.dev.azure.com" => "azuredevops",
            "bitbucket.org" => "bitbucket",
            "codeberg.org" or "gitea.com" => "gitea",
            _ => this.options.Hosts.GetValueOrDefault(name)?.ToLowerInvariant() ?? server?.Kind.ToString().ToLowerInvariant(),
        };
        var token = Application.Credentials.Read(repository.TokenEnvVar);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException($"Pull requests at {name} need a token: choose a connection with one at the repository of the project.");
        }

        var http = httpClients.CreateClient(HttpClientName);
        return kind switch
        {
            "github" => new GitHubHost(http, name, path, token),
            "gitlab" => new GitLabHost(http, name, path, token),
            "azuredevops" => new AzureDevOpsHost(http, name, path, token),
            "gitea" or "forgejo" => new GiteaHost(http, address, path, token),
            "bitbucket" when name.Equals("bitbucket.org", StringComparison.OrdinalIgnoreCase) => new BitbucketHost(http, path, token),
            "bitbucket" => new BitbucketServerHost(http, address, path, token),
            _ => throw new InvalidOperationException($"The code host '{name}' is unknown; add a connection with its address among the resources."),
        };
    }

    private readonly PullRequestOptions options = options.Value;

    private static InvalidOperationException NoCodeHost() => new("The remote 'origin' of the repository is not an https or ssh address of a code host.");

    /// <summary>Host and path of an https or ssh address, without user, port and ".git".</summary>
    internal static (string Host, string Path)? ParseRemote(string remote)
    {
        string host, path;
        if (Uri.TryCreate(remote, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "ssh")
        {
            host = uri!.Scheme != "ssh" ? uri.Authority[(uri.Authority.IndexOf('@') + 1)..] : uri.Host;
            path = Uri.UnescapeDataString(uri.AbsolutePath);
        }
        else if (remote.IndexOf(':') is var colon and > 0 && !remote.Contains("://", StringComparison.Ordinal) && remote[..colon].Contains('@'))
        {
            host = remote[(remote.IndexOf('@') + 1)..colon];
            path = remote[(colon + 1)..];
        }
        else
        {
            return null;
        }

        path = path.Trim('/');
        path = path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
        return path.Contains('/') && !path.Split('/').Any(p => p is "" or "." or "..") ? (host, path) : null;
    }

    private abstract class CodeHost(HttpClient http, string pushUrl, string? gitUser, string token)
    {
        public string PushUrl { get; } = pushUrl;

        protected string Token { get; } = token;

        public IReadOnlyDictionary<string, string> GitSecrets() => new Dictionary<string, string>
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = $"http.{new Uri(this.PushUrl).GetLeftPart(UriPartial.Authority)}/.extraHeader",
            ["GIT_CONFIG_VALUE_0"] = gitUser is null ? "Authorization: Bearer " + this.Token : "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{gitUser}:{this.Token}")),
        };

        public abstract Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken);

        public abstract Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken);

        public abstract Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken);

        public abstract Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken);

        public abstract Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken);

        public abstract Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken);

        protected abstract void Authorize(HttpRequestHeaders headers);

        protected async Task<JsonNode> SendAsync(HttpMethod method, string url, object? content, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(method, url) { Content = content is null ? null : JsonContent.Create(content) };
            request.Headers.UserAgent.ParseAdd("AgentFlowCode");
            request.Headers.Accept.ParseAdd("application/json");
            this.Authorize(request.Headers);
            using var response = await http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"{request.RequestUri!.Host} answered {(int)response.StatusCode} to {method} {request.RequestUri.AbsolutePath}: {(text.Length > 300 ? text[..300] : text)}");
            }

            if (text.Length == 0)
            {
                return new JsonObject();
            }

            try
            {
                return JsonNode.Parse(text) ?? new JsonObject();
            }
            catch (System.Text.Json.JsonException)
            {
                // Azure DevOps shows its sign-in page for a wrong token.
                throw new InvalidOperationException($"{request.RequestUri!.Host} did not answer with data; is the token valid?");
            }
        }

        protected static CheckReport Summarize(IReadOnlyCollection<(string Name, CheckState State)> checks)
        {
            var failed = checks.Where(c => c.State == CheckState.Failed).Select(c => c.Name).ToList();
            return failed.Count > 0 ? new CheckReport(CheckState.Failed, "Failed: " + string.Join(", ", failed))
                : checks.Count == 0 ? new CheckReport(CheckState.None, string.Empty)
                : new CheckReport(checks.Any(c => c.State == CheckState.Pending) ? CheckState.Pending : CheckState.Passed, string.Empty);
        }

        /// <summary>One word against it counts more than any approval.</summary>
        protected static ReviewReport Review(IReadOnlyList<string> against, IReadOnlyList<ReviewComment> comments, IReadOnlyList<string> approved) =>
            against.Count > 0 ? new ReviewReport(ReviewState.ChangesRequested, against, comments)
            : new ReviewReport(approved.Count > 0 ? ReviewState.Approved : ReviewState.Waiting, approved, []);

        protected static ReviewReport Over(bool merged) => new(merged ? ReviewState.Merged : ReviewState.Closed, [], []);

        protected async Task<List<JsonNode>> PagesAsync(string url, CancellationToken cancellationToken)
        {
            var all = new List<JsonNode>();
            for (var page = 1; ; page++)
            {
                var found = (await this.SendAsync(HttpMethod.Get, $"{url}?per_page=100&page={page}", null, cancellationToken)).AsArray();
                all.AddRange(found.Select(n => n!));
                if (found.Count < 100)
                {
                    return all;
                }
            }
        }

        protected static string? Place(string file, string line) => file.Length == 0 ? null : line.Length == 0 ? file.TrimStart('/') : $"{file.TrimStart('/')}:{line}";

        protected static DateTimeOffset? Time(JsonNode? node) =>
            DateTimeOffset.TryParse(Text(node), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var time) ? time : null;

        protected static string Text(JsonNode? node) => node?.ToString() ?? string.Empty;
    }

    private sealed class GitHubHost(HttpClient http, string name, string path, string token)
        : CodeHost(http, $"https://{name}/{path}.git", "x-access-token", token)
    {
        private readonly string api = (name.Equals("github.com", StringComparison.OrdinalIgnoreCase) ? "https://api.github.com" : $"https://{name}/api/v3") + $"/repos/{path}";

        protected override void Authorize(HttpRequestHeaders headers) => headers.Authorization = new AuthenticationHeaderValue("Bearer", this.Token);

        public override async Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken)
        {
            var owner = path.Split('/')[0];
            var open = await this.SendAsync(
                HttpMethod.Get, $"{this.api}/pulls?state=open&head={Uri.EscapeDataString($"{owner}:{branch}")}&base={Uri.EscapeDataString(baseBranch)}", null, cancellationToken);
            var pull = open.AsArray().FirstOrDefault()
                ?? await this.SendAsync(HttpMethod.Post, $"{this.api}/pulls", new { title, body, head = branch, @base = baseBranch }, cancellationToken);
            return new PullRequest(Text(pull["number"]), Text(pull["html_url"]));
        }

        public override async Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var checks = new List<(string, CheckState)>();
            for (var page = 1; ; page++)
            {
                var runs = (await this.SendAsync(HttpMethod.Get, $"{this.api}/commits/{commit}/check-runs?per_page=100&page={page}", null, cancellationToken))["check_runs"]!.AsArray();
                checks.AddRange(runs.Select(run => (
                    Text(run!["name"]),
                    Text(run["status"]) != "completed" ? CheckState.Pending
                        : Text(run["conclusion"]) is "success" or "neutral" or "skipped" ? CheckState.Passed : CheckState.Failed)));
                if (runs.Count < 100)
                {
                    break;
                }
            }

            var status = await this.SendAsync(HttpMethod.Get, $"{this.api}/commits/{commit}/status?per_page=100", null, cancellationToken);
            if (status["statuses"] is JsonArray { Count: > 0 })
            {
                checks.Add(("commit status", Text(status["state"]) switch
                {
                    "success" => CheckState.Passed,
                    "pending" => CheckState.Pending,
                    _ => CheckState.Failed,
                }));
            }

            return Summarize(checks);
        }

        public override async Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var pull = $"{this.api}/pulls/{pullRequest.Id}";
            var state = await this.SendAsync(HttpMethod.Get, pull, null, cancellationToken);
            if (Text(state["state"]) == "closed")
            {
                return Over(Text(state["merged"]) == "true");
            }

            // The last word of each person about exactly this commit.
            var last = (await this.PagesAsync($"{pull}/reviews", cancellationToken))
                .Where(r => Text(r["commit_id"]) == commit && Text(r["state"]) is "APPROVED" or "CHANGES_REQUESTED" or "DISMISSED" && Text(r["user"]?["login"]).Length > 0)
                .GroupBy(r => Text(r["user"]!["login"])).Select(g => g.Last()).ToList();
            List<string> against = [], approved = [];
            var comments = new List<ReviewComment>();
            foreach (var review in last.Where(r => Text(r["state"]) != "DISMISSED"))
            {
                // Anyone can review in a public repository.
                var person = Text(review["user"]!["login"]);
                var access = await this.SendAsync(HttpMethod.Get, $"{this.api}/collaborators/{Uri.EscapeDataString(person)}/permission", null, cancellationToken);
                if (Text(access["permission"]) is not ("admin" or "write"))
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
                comments.AddRange((await this.PagesAsync($"{pull}/reviews/{Text(review["id"])}/comments", cancellationToken))
                    .Select(c => new ReviewComment(Text(c["id"]), person, Place(Text(c["path"]), Text(c["line"] ?? c["original_line"])), Text(c["body"]))));
            }

            return Review(against, comments, approved);
        }

        public override Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Put, $"{this.api}/pulls/{pullRequest.Id}/merge", new { sha = commit }, cancellationToken);

        public override async Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
        {
            var workflow = $"{this.api}/actions/workflows/{Uri.EscapeDataString(pipeline)}";
            var list = $"{workflow}/runs?event=workflow_dispatch&branch={Uri.EscapeDataString(branch)}&per_page=20";
            long Newest(JsonNode runs) => runs["workflow_runs"]!.AsArray().Select(r => (long)r!["id"]!).DefaultIfEmpty(0).Max();
            var before = Newest(await this.SendAsync(HttpMethod.Get, list, null, cancellationToken));
            await this.SendAsync(HttpMethod.Post, $"{workflow}/dispatches", new { @ref = branch, inputs }, cancellationToken);

            // The answer does not name the run; it appears in the list a moment later.
            for (var attempt = 0; attempt < 30; attempt++)
            {
                var runs = await this.SendAsync(HttpMethod.Get, list, null, cancellationToken);
                if (runs["workflow_runs"]!.AsArray().LastOrDefault(r => (long)r!["id"]! > before) is { } run)
                {
                    return new PipelineRun(Text(run["id"]), Text(run["html_url"]));
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }

            throw new InvalidOperationException($"GitHub did not start '{pipeline}' within a minute.");
        }

        public override async Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken)
        {
            var state = await this.SendAsync(HttpMethod.Get, $"{this.api}/actions/runs/{run.Id}", null, cancellationToken);
            return Text(state["status"]) != "completed" ? CheckState.Pending : Text(state["conclusion"]) == "success" ? CheckState.Passed : CheckState.Failed;
        }
    }

    private sealed class GitLabHost(HttpClient http, string name, string path, string token)
        : CodeHost(http, $"https://{name}/{path}.git", "oauth2", token)
    {
        private readonly string api = $"https://{name}/api/v4/projects/{Uri.EscapeDataString(path)}";

        protected override void Authorize(HttpRequestHeaders headers) => headers.Add("PRIVATE-TOKEN", this.Token);

        public override async Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken)
        {
            var open = await this.SendAsync(
                HttpMethod.Get, $"{this.api}/merge_requests?state=opened&source_branch={Uri.EscapeDataString(branch)}&target_branch={Uri.EscapeDataString(baseBranch)}", null, cancellationToken);
            var request = open.AsArray().FirstOrDefault()
                ?? await this.SendAsync(
                    HttpMethod.Post, $"{this.api}/merge_requests",
                    new { title, description = body, source_branch = branch, target_branch = baseBranch }, cancellationToken);
            return new PullRequest(Text(request["iid"]), Text(request["web_url"]));
        }

        public override async Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            // Newest first; an older pipeline of the same commit was repeated.
            var pipelines = (await this.SendAsync(
                HttpMethod.Get, $"{this.api}/merge_requests/{pullRequest.Id}/pipelines", null, cancellationToken)).AsArray();
            var newest = pipelines.FirstOrDefault(p => Text(p!["sha"]) == commit);
            return Summarize(newest is null ? [] : [("pipeline " + Text(newest["web_url"]), Text(newest["status"]) switch
            {
                "success" or "skipped" => CheckState.Passed,
                "failed" or "canceled" => CheckState.Failed,
                _ => CheckState.Pending,
            })]);
        }

        public override async Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var request = $"{this.api}/merge_requests/{pullRequest.Id}";
            var state = await this.SendAsync(HttpMethod.Get, request, null, cancellationToken);
            if (Text(state["state"]) is "merged" or "closed")
            {
                return Over(Text(state["state"]) == "merged");
            }

            var against = (await this.PagesAsync($"{request}/reviewers", cancellationToken)).Where(r => Text(r["state"]) == "requested_changes")
                .Select(r => Text(r["user"]?["username"])).ToList();
            if (against.Count > 0)
            {
                var comments = (await this.PagesAsync($"{request}/discussions", cancellationToken)).SelectMany(d => d["notes"]!.AsArray())
                    .Where(n => Text(n!["resolvable"]) == "true" && Text(n["resolved"]) != "true" && against.Contains(Text(n["author"]?["username"])))
                    .Select(n => new ReviewComment(Text(n!["id"]), Text(n["author"]!["username"]), Place(Text(n["position"]?["new_path"]), Text(n["position"]?["new_line"])), Text(n["body"]))).ToList();
                comments.AddRange(against.Where(p => comments.All(c => c.Author != p)).Select(p => new ReviewComment($"by-{p}", p, null, "asked for changes.")));
                return Review(against, comments, []);
            }

            // An approval stays at a new commit unless the project resets it, so
            // only one given after this commit arrived counts.
            var versions = (await this.PagesAsync($"{request}/versions", cancellationToken)).ToList();
            var since = versions.Where(v => Text(v["head_commit_sha"]) == commit).Select(v => Time(v["created_at"])).Max();
            var approvals = await this.SendAsync(HttpMethod.Get, $"{request}/approvals", null, cancellationToken);
            return Review([], [], [.. (approvals["approved_by"] as JsonArray ?? [])
                .Where(a => since is not null && (Time(a!["approved_at"]) is { } at ? at >= since : versions.Count == 1)).Select(a => Text(a!["user"]?["username"]))]);
        }

        public override Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Put, $"{this.api}/merge_requests/{pullRequest.Id}/merge", new { sha = commit }, cancellationToken);

        public override async Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
        {
            var run = await this.SendAsync(
                HttpMethod.Post, $"{this.api}/pipeline",
                new { @ref = branch, variables = inputs.Select(i => new { key = "AGENTFLOW_" + i.Key.ToUpperInvariant(), value = i.Value }) }, cancellationToken);
            return new PipelineRun(Text(run["id"]), Text(run["web_url"]));
        }

        public override async Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken) =>
            Text((await this.SendAsync(HttpMethod.Get, $"{this.api}/pipelines/{run.Id}", null, cancellationToken))["status"]) switch
            {
                "success" => CheckState.Passed,
                "failed" or "canceled" or "skipped" => CheckState.Failed,
                _ => CheckState.Pending,
            };
    }

    private sealed class AzureDevOpsHost : CodeHost
    {
        private const string Version = "api-version=7.1";
        private readonly string project;
        private readonly string repository;
        private readonly string webUrl;

        public AzureDevOpsHost(HttpClient http, string name, string path, string token)
            : this(http, Address(name, path), token)
        {
        }

        private AzureDevOpsHost(HttpClient http, (string Project, string Repository) address, string token)
            : base(http, $"{address.Project}/_git/{address.Repository}", "pat", token)
        {
            this.project = address.Project;
            this.repository = $"{address.Project}/_apis/git/repositories/{address.Repository}";
            this.webUrl = this.PushUrl;
        }

        protected override void Authorize(HttpRequestHeaders headers) =>
            headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + this.Token)));

        public override async Task<PullRequest> OpenAsync(string branch, string baseBranch, string title, string body, CancellationToken cancellationToken)
        {
            string source = $"refs/heads/{branch}", target = $"refs/heads/{baseBranch}";
            var open = await this.SendAsync(
                HttpMethod.Get,
                $"{this.repository}/pullrequests?searchCriteria.status=active&searchCriteria.sourceRefName={Uri.EscapeDataString(source)}&searchCriteria.targetRefName={Uri.EscapeDataString(target)}&{Version}",
                null, cancellationToken);
            var pull = open["value"]?.AsArray().FirstOrDefault()
                ?? await this.SendAsync(
                    HttpMethod.Post, $"{this.repository}/pullrequests?{Version}",
                    // Azure DevOps refuses a longer description.
                    new { sourceRefName = source, targetRefName = target, title, description = body.Length > 4000 ? body[..4000] : body }, cancellationToken);
            var id = Text(pull["pullRequestId"]);
            return new PullRequest(id, $"{this.webUrl}/pullrequest/{id}");
        }

        public override async Task<CheckReport> ChecksAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            // Builds and other rules of the target branch are policies here.
            var pull = await this.PullAsync(pullRequest, cancellationToken);
            if (Text(pull["lastMergeSourceCommit"]?["commitId"]) != commit)
            {
                return new CheckReport(CheckState.Pending, "The pull request does not stand at this commit yet.");
            }

            var artifact = $"vstfs:///CodeReview/CodeReviewId/{Text(pull["repository"]?["project"]?["id"])}/{pullRequest.Id}";
            var evaluations = await this.SendAsync(
                HttpMethod.Get, $"{this.project}/_apis/policy/evaluations?artifactId={Uri.EscapeDataString(artifact)}&{Version}-preview.1", null, cancellationToken);
            return Summarize([.. evaluations["value"]!.AsArray()
                .Where(e => Text(e!["status"]) != "notApplicable" && Text(e["configuration"]?["isBlocking"]) != "false")
                .Select(e => (Text(e!["configuration"]?["type"]?["displayName"]), Text(e["status"]) switch
                {
                    "approved" => CheckState.Passed,
                    "rejected" or "broken" => CheckState.Failed,
                    _ => CheckState.Pending,
                }))]);
        }

        public override async Task<ReviewReport> ReviewAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            var pull = await this.PullAsync(pullRequest, cancellationToken);
            if (Text(pull["status"]) is "completed" or "abandoned")
            {
                return Over(Text(pull["status"]) == "completed");
            }

            var path = $"{this.repository}/pullrequests/{pullRequest.Id}";
            var threads = (await this.SendAsync(HttpMethod.Get, $"{path}/threads?{Version}", null, cancellationToken))["value"]!.AsArray();
            var people = (pull["reviewers"] as JsonArray ?? []).Where(r => Text(r!["isContainer"]) != "true").Select(r => (Id: Text(r!["id"]), Name: Text(r["displayName"]), Vote: (int?)r["vote"] ?? 0)).ToList();
            var against = people.Where(p => p.Vote < 0).ToList();
            if (against.Count > 0)
            {
                var comments = threads.Where(t => Text(t!["status"]) is "active" or "pending").SelectMany(t => t!["comments"]!.AsArray()
                    .Where(c => Text(c!["commentType"]) == "text" && against.Any(p => p.Id == Text(c["author"]?["id"])))
                    .Select(c => new ReviewComment(
                        $"{Text(t["id"])}-{Text(c!["id"])}", Text(c["author"]!["displayName"]), Place(Text(t["threadContext"]?["filePath"]), Text(t["threadContext"]?["rightFileStart"]?["line"])), Text(c["content"])))).ToList();
                comments.AddRange(against.Where(p => comments.All(c => c.Author != p.Name)).Select(p => new ReviewComment($"by-{p.Id}", p.Name, null, "asked for changes.")));
                return Review([.. against.Select(p => p.Name)], comments, []);
            }

            // A vote stays at a new commit unless a policy resets it, so only one
            // given after this commit arrived counts. Votes are threads, too.
            var iterations = (await this.SendAsync(HttpMethod.Get, $"{path}/iterations?{Version}", null, cancellationToken))["value"]!.AsArray();
            var since = iterations.Where(i => Text(i!["sourceRefCommit"]?["commitId"]) == commit).Select(i => Time(i!["createdDate"])).Max();
            bool VotedSince(string person) => since is not null && threads.Any(t =>
                Text(t!["properties"]?["CodeReviewThreadType"]?["$value"]) == "VoteUpdate" && Time(t["publishedDate"]) >= since
                && t["comments"]!.AsArray().Any(c => Text(c!["author"]?["id"]) == person));
            return Review([], [], [.. people.Where(p => p.Vote > 0 && VotedSince(p.Id)).Select(p => p.Name)]);
        }

        public override async Task MergeAsync(PullRequest pullRequest, string commit, CancellationToken cancellationToken)
        {
            await this.SendAsync(
                HttpMethod.Patch, $"{this.repository}/pullrequests/{pullRequest.Id}?{Version}",
                new { status = "completed", lastMergeSourceCommit = new { commitId = commit } }, cancellationToken);

            // The merge itself happens after the answer.
            for (var attempt = 0; attempt < 30; attempt++)
            {
                var pull = await this.PullAsync(pullRequest, cancellationToken);
                if (Text(pull["status"]) == "completed")
                {
                    return;
                }

                if (Text(pull["mergeStatus"]) is "conflicts" or "failure" or "rejectedByPolicy")
                {
                    throw new InvalidOperationException($"Azure DevOps did not merge: {Text(pull["mergeStatus"])}.");
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }

            throw new InvalidOperationException("Azure DevOps did not finish the merge within a minute.");
        }

        public override async Task<PipelineRun> StartAsync(string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
        {
            var runs = $"{this.project}/_apis/pipelines/{Uri.EscapeDataString(pipeline)}/runs";
            var run = await this.SendAsync(
                HttpMethod.Post, $"{runs}?{Version}",
                new { resources = new { repositories = new { self = new { refName = $"refs/heads/{branch}" } } }, templateParameters = inputs }, cancellationToken);
            return new PipelineRun($"{pipeline}/runs/{Text(run["id"])}", Text(run["_links"]?["web"]?["href"]));
        }

        public override async Task<CheckState> StateAsync(PipelineRun run, CancellationToken cancellationToken)
        {
            var state = await this.SendAsync(HttpMethod.Get, $"{this.project}/_apis/pipelines/{run.Id}?{Version}", null, cancellationToken);
            return Text(state["state"]) != "completed" ? CheckState.Pending : Text(state["result"]) == "succeeded" ? CheckState.Passed : CheckState.Failed;
        }

        private Task<JsonNode> PullAsync(PullRequest pullRequest, CancellationToken cancellationToken) =>
            this.SendAsync(HttpMethod.Get, $"{this.repository}/pullrequests/{pullRequest.Id}?{Version}", null, cancellationToken);

        /// <summary>".../project/_git/repository" (https) or "v3/organization/project/repository" (ssh).</summary>
        private static (string Project, string Repository) Address(string name, string path)
        {
            var parts = path.Split('/').Select(Uri.EscapeDataString).ToArray();
            if (parts is ["v3", var organization, var sshProject, var sshRepository])
            {
                return ($"https://{(name.StartsWith("ssh.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name)}/{organization}/{sshProject}", sshRepository);
            }

            return parts.Length >= 4 && parts[^2] == "_git"
                ? ($"https://{name}/{string.Join('/', parts[..^2])}", parts[^1])
                : throw new InvalidOperationException("The remote 'origin' is not an Azure DevOps repository address.");
        }
    }
}
