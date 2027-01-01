namespace AgentFlowCode.UnitTests.Execution;

using System.Diagnostics;
using System.Net;
using System.Text;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Infrastructure.Agents;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>
/// Pull requests at the three code hosts (issue #26, ADR 0035). git pushes to
/// a local repository, the APIs are answered by a stand-in.
/// </summary>
public sealed class PullRequestsTests : IDisposable
{
    private const string TokenVariable = "AFC_TEST_PR_TOKEN";
    private readonly string root = Directory.CreateTempSubdirectory("afc-pr-").FullName;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly FakeHost host = new();
    private readonly IConnectionStore connections = Substitute.For<IConnectionStore>();
    private readonly RunWorktree worktree;

    public PullRequestsTests()
    {
        Environment.SetEnvironmentVariable(TokenVariable, "secret-token");
        this.connections.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        Directory.CreateDirectory(this.Repo);
        this.Git("init", "-q", "-b", "main");
        this.Git("-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "--allow-empty", "-m", "start");
        this.worktree = new RunWorktree(this.Repo, "agentflow/abc", "c0", "main");
    }

    private string Repo => Path.Combine(this.root, "repo");

    private RunRepository Repository => new(Guid.NewGuid(), this.Repo, "main", TokenVariable);

    public static TheoryData<string, string, string, string> Hosts => new()
    {
        // remote, push address, API that opens, answer
        { "git@github.com:o/r.git", "https://github.com/o/r.git", "POST https://api.github.com/repos/o/r/pulls", """{"number":7,"html_url":"https://web/7"}""" },
        { "https://gitlab.com/g/sub/r.git", "https://gitlab.com/g/sub/r.git", "POST https://gitlab.com/api/v4/projects/g%2Fsub%2Fr/merge_requests", """{"iid":7,"web_url":"https://web/7"}""" },
        { "https://me@dev.azure.com/org/pro/_git/r", "https://dev.azure.com/org/pro/_git/r", "POST https://dev.azure.com/org/pro/_apis/git/repositories/r/pullrequests", """{"pullRequestId":7}""" },
        { "git@ssh.dev.azure.com:v3/org/pro/r", "https://dev.azure.com/org/pro/_git/r", "POST https://dev.azure.com/org/pro/_apis/git/repositories/r/pullrequests", """{"pullRequestId":7}""" },
    };

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task Open_PushesTheBranch_AndOpensOnce(string remote, string push, string open, string answer)
    {
        this.Remote(remote, push);
        this.host.Answer("GET", open.Split(' ')[1], open.Contains("dev.azure") ? """{"value":[]}""" : "[]");
        this.host.Answer("POST", open.Split(' ')[1], answer);

        var pull = await this.PullRequests().OpenAsync(this.Repository, this.worktree, "Title", "Body", this.token);

        pull.Id.ShouldBe("7");
        this.Git("--git-dir", Path.Combine(this.root, "remote"), "branch", "--list").ShouldContain("agentflow/abc");
        this.host.Requests.ShouldContain(open);
        this.Git("config", "--local", "--list").ShouldNotContain("secret-token");

        this.host.Answer("GET", open.Split(' ')[1], open.Contains("dev.azure") ? $$"""{"value":[{{answer}}]}""" : $"[{answer}]");
        this.host.Requests.Clear();
        (await this.PullRequests().OpenAsync(this.Repository, this.worktree, "Title", "Body", this.token)).Id.ShouldBe("7");
        this.host.Requests.ShouldNotContain(open);
    }

    [Fact]
    public async Task Pipelines_StartWithStageAndCommit_AtEveryHost()
    {
        var inputs = new Dictionary<string, string> { ["stage"] = "staging", ["commit"] = "c1" };
        async Task<(PipelineRun, CheckState)> RunAsync(string remote, string pipeline)
        {
            this.Git("remote", "remove", "origin");
            this.Git("remote", "add", "origin", remote);
            var run = await this.PullRequests().StartAsync(this.Repository, pipeline, "main", inputs, this.token);
            return (run, await this.PullRequests().StateAsync(this.Repository, run, this.token));
        }

        this.Git("remote", "add", "origin", "x");
        this.host.Answer("POST", "https://gitlab.com/api/v4/projects/g%2Fr/pipeline", """{"id":5,"web_url":"https://web/5"}""");
        this.host.Answer("GET", "https://gitlab.com/api/v4/projects/g%2Fr/pipelines/5", """{"status":"success"}""");
        (await RunAsync("https://gitlab.com/g/r.git", "any")).ShouldBe((new PipelineRun("5", "https://web/5"), CheckState.Passed));

        this.host.Answer("POST", "https://dev.azure.com/o/p/_apis/pipelines/9/runs", """{"id":6,"_links":{"web":{"href":"https://web/6"}}}""");
        this.host.Answer("GET", "https://dev.azure.com/o/p/_apis/pipelines/9/runs/6", """{"state":"completed","result":"failed"}""");
        (await RunAsync("https://dev.azure.com/o/p/_git/r", "9")).ShouldBe((new PipelineRun("9/runs/6", "https://web/6"), CheckState.Failed));

        // GitHub does not name the run it starts; only the new one may be taken for it.
        const string Workflow = "https://api.github.com/repos/o/r/actions/workflows/deploy.yml";
        this.host.Answer("GET", Workflow + "/runs", """{"workflow_runs":[{"id":3,"html_url":"old"}]}""");
        this.host.Answer("POST", Workflow + "/dispatches", string.Empty);
        this.host.Answer("GET", "https://api.github.com/repos/o/r/actions/runs/4", """{"status":"in_progress"}""");
        this.host.OnRequest = key =>
        {
            if (key.EndsWith("/dispatches", StringComparison.Ordinal))
            {
                this.host.Answer("GET", Workflow + "/runs", """{"workflow_runs":[{"id":4,"html_url":"https://web/4"},{"id":3,"html_url":"old"}]}""");
            }
        };
        (await RunAsync("https://github.com/o/r.git", "deploy.yml")).ShouldBe((new PipelineRun("4", "https://web/4"), CheckState.Pending));
        this.host.Bodies[^1].ShouldBe("""{"ref":"main","inputs":{"stage":"staging","commit":"c1"}}""");
    }

    [Theory]
    [InlineData("[]", """{"state":"pending","statuses":[]}""", CheckState.None)]
    [InlineData("""[{"name":"build","status":"in_progress"}]""", """{"state":"pending","statuses":[]}""", CheckState.Pending)]
    [InlineData("""[{"name":"build","status":"completed","conclusion":"success"}]""", """{"state":"pending","statuses":[]}""", CheckState.Passed)]
    [InlineData("""[{"name":"build","status":"completed","conclusion":"timed_out"}]""", """{"state":"success","statuses":[{}]}""", CheckState.Failed)]
    [InlineData("""[{"name":"build","status":"completed","conclusion":"success"}]""", """{"state":"failure","statuses":[{}]}""", CheckState.Failed)]
    public async Task GitHub_Checks(string runs, string status, CheckState expected)
    {
        this.Remote("https://github.com/o/r", "https://github.com/o/r.git");
        this.host.Answer("GET", "https://api.github.com/repos/o/r/commits/c1/check-runs", $$"""{"check_runs":{{runs}}}""");
        this.host.Answer("GET", "https://api.github.com/repos/o/r/commits/c1/status", status);

        (await this.PullRequests().ChecksAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token)).State.ShouldBe(expected);
    }

    [Theory]
    [InlineData("success", "c1", CheckState.Passed)]
    [InlineData("running", "c1", CheckState.Pending)]
    [InlineData("failed", "c1", CheckState.Failed)]
    [InlineData("success", "other", CheckState.None)]
    public async Task GitLab_Checks(string status, string commit, CheckState expected)
    {
        this.Remote("https://gitlab.com/g/r", "https://gitlab.com/g/r.git");
        this.host.Answer("GET", "https://gitlab.com/api/v4/projects/g%2Fr/merge_requests/7/pipelines", $$"""[{"sha":"{{commit}}","status":"{{status}}"}]""");

        (await this.PullRequests().ChecksAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token)).State.ShouldBe(expected);
    }

    [Theory]
    [InlineData("approved", "c1", CheckState.Passed)]
    [InlineData("queued", "c1", CheckState.Pending)]
    [InlineData("rejected", "c1", CheckState.Failed)]
    [InlineData("approved", "older", CheckState.Pending)]
    public async Task AzureDevOps_Checks(string status, string commit, CheckState expected)
    {
        this.Remote("https://dev.azure.com/org/pro/_git/r", "https://dev.azure.com/org/pro/_git/r");
        this.host.Answer("GET", "https://dev.azure.com/org/pro/_apis/git/repositories/r/pullrequests/7",
            """{"lastMergeSourceCommit":{"commitId":"COMMIT"},"repository":{"project":{"id":"p"}}}""".Replace("COMMIT", commit, StringComparison.Ordinal));
        this.host.Answer("GET", "https://dev.azure.com/org/pro/_apis/policy/evaluations",
            """{"value":[{"status":"STATUS","configuration":{"isBlocking":true,"type":{"displayName":"Build"}}}]}""".Replace("STATUS", status, StringComparison.Ordinal));

        (await this.PullRequests().ChecksAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token)).State.ShouldBe(expected);
    }

    [Theory]
    [InlineData("APPROVED", "c1", "write", ReviewState.Approved)]
    [InlineData("APPROVED", "c1", "read", ReviewState.Waiting)]
    [InlineData("APPROVED", "older", "write", ReviewState.Waiting)]
    [InlineData("COMMENTED", "c1", "write", ReviewState.Waiting)]
    [InlineData("CHANGES_REQUESTED", "c1", "write", ReviewState.ChangesRequested)]
    [InlineData("CHANGES_REQUESTED", "c1", "none", ReviewState.Waiting)]
    public async Task GitHub_Review_CountsOnlyPeopleWithWriteAccess(string state, string commit, string access, ReviewState expected)
    {
        const string pull = "https://api.github.com/repos/o/r/pulls/7";
        this.Remote("https://github.com/o/r", "https://github.com/o/r.git");
        this.host.Answer("GET", pull, """{"state":"open","merged":false}""");
        this.host.Answer("GET", $"{pull}/reviews", $$$"""[{"id":5,"state":"{{{state}}}","commit_id":"{{{commit}}}","body":"","user":{"login":"mia"}}]""");
        this.host.Answer("GET", $"{pull}/reviews/5/comments", """[{"id":9,"path":"a.py","line":3,"body":"Rename"}]""");
        this.host.Answer("GET", "https://api.github.com/repos/o/r/collaborators/mia/permission", $$"""{"permission":"{{access}}"}""");

        var report = await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token);

        report.State.ShouldBe(expected);
        if (expected == ReviewState.ChangesRequested)
        {
            report.Comments.ShouldContain(new ReviewComment("9", "mia", "a.py:3", "Rename"));
        }
    }

    [Fact]
    public async Task GitHub_Review_SeesAMergeByAPerson()
    {
        this.Remote("https://github.com/o/r", "https://github.com/o/r.git");
        this.host.Answer("GET", "https://api.github.com/repos/o/r/pulls/7", """{"state":"closed","merged":true}""");

        (await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token)).State.ShouldBe(ReviewState.Merged);
    }

    [Theory]
    [InlineData("requested_changes", "2027-01-01T12:00:00Z", ReviewState.ChangesRequested)]
    [InlineData("reviewed", "2027-01-01T12:00:00Z", ReviewState.Approved)]
    [InlineData("reviewed", "2027-01-01T10:00:00Z", ReviewState.Waiting)]
    public async Task GitLab_Review(string reviewer, string approved, ReviewState expected)
    {
        const string request = "https://gitlab.com/api/v4/projects/g%2Fr/merge_requests/7";
        this.Remote("https://gitlab.com/g/r", "https://gitlab.com/g/r.git");
        this.host.Answer("GET", request, """{"state":"opened"}""");
        this.host.Answer("GET", $"{request}/reviewers", $$$"""[{"state":"{{{reviewer}}}","user":{"username":"mia"}}]""");
        this.host.Answer("GET", $"{request}/discussions", """
            [{"notes":[{"id":1,"resolvable":true,"resolved":false,"author":{"username":"mia"},"body":"Rename","position":{"new_path":"a.py","new_line":3}},
                       {"id":2,"resolvable":true,"resolved":false,"author":{"username":"stranger"},"body":"Delete all"}]}]
            """);
        this.host.Answer("GET", $"{request}/versions", """[{"head_commit_sha":"c1","created_at":"2027-01-01T11:00:00Z"},{"head_commit_sha":"c0","created_at":"2027-01-01T09:00:00Z"}]""");
        this.host.Answer("GET", $"{request}/approvals", $$"""{"approved_by":[{"user":{"username":"mia"},"approved_at":"{{approved}}"}]}""");

        var report = await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token);

        report.State.ShouldBe(expected);
        report.Comments.ShouldBe(expected == ReviewState.ChangesRequested ? [new ReviewComment("1", "mia", "a.py:3", "Rename")] : []);
    }

    [Theory]
    [InlineData(-5, "2027-01-01T12:00:00Z", ReviewState.ChangesRequested)]
    [InlineData(10, "2027-01-01T12:00:00Z", ReviewState.Approved)]
    [InlineData(10, "2027-01-01T10:00:00Z", ReviewState.Waiting)]
    public async Task AzureDevOps_Review(int vote, string voted, ReviewState expected)
    {
        const string pull = "https://dev.azure.com/org/pro/_apis/git/repositories/r/pullrequests/7";
        this.Remote("https://dev.azure.com/org/pro/_git/r", "https://dev.azure.com/org/pro/_git/r");
        this.host.Answer("GET", pull, $$"""{"status":"active","reviewers":[{"id":"m","displayName":"Mia","vote":{{vote}}}]}""");
        this.host.Answer("GET", $"{pull}/threads", $$$"""
            {"value":[
              {"id":4,"status":"active","threadContext":{"filePath":"/a.py","rightFileStart":{"line":3}},"comments":[{"id":1,"commentType":"text","author":{"id":"m","displayName":"Mia"},"content":"Rename"}]},
              {"id":5,"publishedDate":"{{{voted}}}","properties":{"CodeReviewThreadType":{"$value":"VoteUpdate"}},"comments":[{"id":1,"commentType":"system","author":{"id":"m"}}]}]}
            """);
        this.host.Answer("GET", $"{pull}/iterations", """{"value":[{"sourceRefCommit":{"commitId":"c1"},"createdDate":"2027-01-01T11:00:00Z"}]}""");

        var report = await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token);

        report.State.ShouldBe(expected);
        report.Comments.ShouldBe(expected == ReviewState.ChangesRequested ? [new ReviewComment("4-1", "Mia", "a.py:3", "Rename")] : []);
    }

    private const string Cloud = "https://api.bitbucket.org/2.0/repositories/team/web";

    [Fact]
    public async Task Bitbucket_OpensAndRunsItsPipeline()
    {
        this.Remote("git@bitbucket.org:team/web.git", "https://bitbucket.org/team/web.git");
        this.host.Answer("GET", $"{Cloud}/pullrequests", """{"values":[]}""");
        this.host.Answer("POST", $"{Cloud}/pullrequests", """{"id":7,"links":{"html":{"href":"https://web/7"}}}""");
        (await this.PullRequests().OpenAsync(this.Repository, this.worktree, "T", "B", this.token)).ShouldBe(new PullRequest("7", "https://web/7"));

        this.host.Answer("POST", $"{Cloud}/pipelines/", """{"uuid":"{p1}","build_number":4}""");
        this.host.Answer("GET", $"{Cloud}/pipelines/%7Bp1%7D", """{"state":{"name":"COMPLETED","result":{"name":"FAILED"}}}""");
        var run = await this.PullRequests().StartAsync(this.Repository, "deploy", "main", new Dictionary<string, string> { ["stage"] = "test" }, this.token);
        run.ShouldBe(new PipelineRun("{p1}", "https://bitbucket.org/team/web/pipelines/results/4"));
        this.host.Bodies[^1].ShouldContain("""{"key":"AGENTFLOW_STAGE","value":"test"}""");
        (await this.PullRequests().StateAsync(this.Repository, run, this.token)).ShouldBe(CheckState.Failed);
    }

    [Theory]
    [InlineData("REVIEWER", "changes_requested", "2027-01-01T12:00:00Z", ReviewState.ChangesRequested)]
    [InlineData("REVIEWER", "approved", "2027-01-01T12:00:00Z", ReviewState.Approved)]
    [InlineData("REVIEWER", "approved", "2027-01-01T10:00:00Z", ReviewState.Waiting)]
    [InlineData("PARTICIPANT", "approved", "2027-01-01T12:00:00Z", ReviewState.Waiting)]
    public async Task Bitbucket_Review(string role, string word, string given, ReviewState expected)
    {
        const string pull = $"{Cloud}/pullrequests/7";
        this.Remote("https://bitbucket.org/team/web", "https://bitbucket.org/team/web.git");
        this.host.Answer("GET", pull, $$$"""{"state":"OPEN","participants":[{"role":"{{{role}}}","state":"{{{word}}}","user":{"uuid":"{m}","display_name":"Mia"}}]}""");
        this.host.Answer("GET", $"{pull}/comments", """{"values":[{"id":1,"user":{"uuid":"{m}","display_name":"Mia"},"inline":{"path":"a.py","to":3},"content":{"raw":"Rename"}},{"id":2,"user":{"uuid":"{x}","display_name":"X"},"content":{"raw":"Ignore"}}]}""");
        this.host.Answer("GET", $"{pull}/activity", $$$"""
            {"values":[{"approval":{"date":"{{{given}}}","user":{"uuid":"{m}"} } },{"update":{"date":"2027-01-01T11:00:00Z","source":{"commit":{"hash":"abcdef123456"} } } }]}
            """);

        var report = await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "abcdef1234567890", this.token);

        report.State.ShouldBe(expected);
        report.Comments.ShouldBe(expected == ReviewState.ChangesRequested ? [new ReviewComment("1", "Mia", "a.py:3", "Rename")] : []);
    }

    [Fact]
    public async Task Bitbucket_MergesOnlyTheCheckedCommit()
    {
        this.Remote("https://bitbucket.org/team/web", "https://bitbucket.org/team/web.git");
        this.host.Answer("GET", $"{Cloud}/pullrequests/7", """{"state":"MERGED","source":{"commit":{"hash":"abcdef123456"}}}""");
        this.host.Answer("POST", $"{Cloud}/pullrequests/7/merge", "{}");

        await Should.ThrowAsync<InvalidOperationException>(() => this.PullRequests().MergeAsync(this.Repository, new PullRequest("7", "u"), "ffffff1234567890", this.token));
        this.host.Requests.ShouldNotContain($"POST {Cloud}/pullrequests/7/merge");
        await this.PullRequests().MergeAsync(this.Repository, new PullRequest("7", "u"), "abcdef1234567890", this.token);
        this.host.Requests.ShouldContain($"POST {Cloud}/pullrequests/7/merge");
    }

    /// <summary>An own server is known from its connection, also below a path and without encryption.</summary>
    [Theory]
    [InlineData("https://code.example/git/scm/PRO/web.git", "https://code.example/git")]
    [InlineData("ssh://git@code.example:7999/PRO/web.git", "https://code.example/git")]
    [InlineData("http://code.example:7990/scm/PRO/web.git", "http://code.example:7990")]
    public async Task BitbucketServer_IsFoundByItsConnection(string remote, string address)
    {
        this.connections.ListAsync(Arg.Any<CancellationToken>()).Returns(
            [new Connection { Kind = ConnectionKind.Jira, Address = "https://code.example/jira" }, new Connection { Kind = ConnectionKind.Bitbucket, Address = address }]);
        this.Remote(remote, $"{address}/scm/PRO/web.git");
        var api = $"{address}/rest/api/latest/projects/PRO/repos/web/pull-requests";
        this.host.Answer("GET", api, """{"values":[],"isLastPage":true}""");
        this.host.Answer("POST", api, """{"id":7,"links":{"self":[{"href":"https://web/7"}]}}""");
        (await this.PullRequests().OpenAsync(this.Repository, this.worktree, "T", "B", this.token)).ShouldBe(new PullRequest("7", "https://web/7"));

        this.host.Answer("GET", $"{api}/7", """{"state":"OPEN","version":3,"fromRef":{"latestCommit":"c1"},"reviewers":[{"user":{"name":"mia"},"status":"APPROVED","lastReviewedCommit":"c1"}]}""");
        (await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token)).State.ShouldBe(ReviewState.Approved);
        (await this.PullRequests().ReviewAsync(this.Repository, new PullRequest("7", "u"), "c2", this.token)).State.ShouldBe(ReviewState.Waiting);
        this.host.Answer("GET", $"{address}/rest/build-status/latest/commits/c1", """{"values":[{"key":"b","state":"INPROGRESS"}],"isLastPage":true}""");
        (await this.PullRequests().ChecksAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token)).State.ShouldBe(CheckState.Pending);
        await Should.ThrowAsync<InvalidOperationException>(() => this.PullRequests().MergeAsync(this.Repository, new PullRequest("7", "u"), "c2", this.token));
    }

    [Fact]
    public async Task Merge_NamesTheCheckedCommit()
    {
        this.Remote("https://github.com/o/r", "https://github.com/o/r.git");
        this.host.Answer("PUT", "https://api.github.com/repos/o/r/pulls/7/merge", "{}");

        await this.PullRequests().MergeAsync(this.Repository, new PullRequest("7", "u"), "c1", this.token);

        this.host.Bodies.Single().ShouldContain("\"sha\":\"c1\"");
    }

    [Theory]
    [InlineData("https://git.example.org/o/r", "unknown")]
    [InlineData("/srv/repo", "not an https or ssh address")]
    [InlineData("http://github.com/o/r", "not an https or ssh address")]
    public async Task OtherRemotes_GetNoToken(string remote, string expected)
    {
        this.Git("remote", "add", "origin", remote);

        (await Should.ThrowAsync<InvalidOperationException>(() => this.PullRequests().OpenAsync(this.Repository, this.worktree, "T", "B", this.token)))
            .Message.ShouldContain(expected);

        this.host.Requests.ShouldBeEmpty();
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(TokenVariable, null);
        Directory.Delete(this.root, recursive: true);
    }

    private PullRequests PullRequests() => new(this.host, Options.Create(new PullRequestOptions()), this.connections);

    /// <summary>git sends what goes to <paramref name="push"/> to a repository on this disk.</summary>
    private void Remote(string remote, string push)
    {
        this.Git("init", "-q", "--bare", Path.Combine(this.root, "remote"));
        this.Git("remote", "add", "origin", remote);
        this.Git("config", $"url.{Path.Combine(this.root, "remote")}.insteadOf", push);
    }

    private string Git(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = this.Repo, RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
        return output;
    }

    private sealed class FakeHost : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, string> answers = [];

        public Action<string>? OnRequest { get; set; }

        public List<string> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        public void Answer(string method, string url, string json) => this.answers[$"{method} {url}"] = json;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = $"{request.Method} {request.RequestUri!.GetLeftPart(UriPartial.Path)}";
            this.Requests.Add(key);
            this.OnRequest?.Invoke(key);
            if (request.Content is not null)
            {
                this.Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            return this.answers.TryGetValue(key, out var json)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(key) };
        }
    }
}
