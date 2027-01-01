namespace AgentFlowCode.UnitTests.Execution;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>The pull requests of a project, read from every code host and kept for a moment (ADR 0061).</summary>
public sealed class PullRequestListTests
{
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public static TheoryData<string, ConnectionKind?, string, string> Hosts => new()
    {
        {
            "https://github.com/o/r", null, "https://api.github.com/repos/o/r/pulls",
            """[{"number":7,"title":"T","html_url":"https://web/7","user":{"login":"mia"},"head":{"ref":"fix","sha":"c1","label":"o:fix","repo":{"full_name":"o/r"}},"base":{"ref":"main","repo":{"full_name":"o/r"}},"state":"open","draft":true,"updated_at":"2027-01-01T10:00:00Z"}]"""
        },
        {
            "https://gitlab.com/g/r", null, "https://gitlab.com/api/v4/projects/g%2Fr/merge_requests",
            """[{"iid":7,"title":"T","web_url":"https://web/7","author":{"username":"mia"},"source_branch":"fix","target_branch":"main","sha":"c1","state":"opened","draft":true,"has_conflicts":false,"updated_at":"2027-01-01T10:00:00Z"}]"""
        },
        {
            "https://dev.azure.com/o/p/_git/r", null, "https://dev.azure.com/o/p/_apis/git/repositories/r/pullrequests",
            """{"value":[{"pullRequestId":7,"title":"T","createdBy":{"displayName":"mia"},"sourceRefName":"refs/heads/fix","targetRefName":"refs/heads/main","lastMergeSourceCommit":{"commitId":"c1"},"status":"active","isDraft":true,"creationDate":"2027-01-01T10:00:00Z","mergeStatus":"succeeded"}]}"""
        },
        {
            "https://code.example/o/r", ConnectionKind.Gitea, "https://code.example/api/v1/repos/o/r/pulls",
            """[{"number":7,"title":"T","html_url":"https://web/7","user":{"login":"mia"},"head":{"label":"fix","ref":"fix","sha":"c1"},"base":{"ref":"main"},"state":"open","draft":true,"merged":false,"updated_at":"2027-01-01T10:00:00Z"}]"""
        },
        {
            "https://bitbucket.org/o/r", null, "https://api.bitbucket.org/2.0/repositories/o/r/pullrequests",
            """{"values":[{"id":7,"title":"T","links":{"html":{"href":"https://web/7"}},"author":{"display_name":"mia"},"source":{"branch":{"name":"fix"},"commit":{"hash":"c1"}},"destination":{"branch":{"name":"main"}},"state":"OPEN","draft":true,"updated_on":"2027-01-01T10:00:00Z"}]}"""
        },
        {
            "https://code.example/scm/o/r.git", ConnectionKind.Bitbucket, "https://code.example/rest/api/latest/projects/o/repos/r/pull-requests",
            """{"values":[{"id":7,"title":"T","links":{"self":[{"href":"https://web/7"}]},"author":{"user":{"displayName":"mia"}},"fromRef":{"displayId":"fix","latestCommit":"c1"},"toRef":{"displayId":"main"},"state":"OPEN","draft":true,"updatedDate":1798797600000}]}"""
        },
    };

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task EveryHost_ListsTheSame(string location, ConnectionKind? kind, string list, string answer)
    {
        var host = new Host { Answers = { [list] = answer } };
        var found = (await Requests(host, kind).ListAsync(Repository(location), this.token)).ShouldNotBeNull().ShouldHaveSingleItem();

        (found.Id, found.Title, found.Author, found.From, found.To, found.Commit, found.State, found.IsDraft).ShouldBe(("7", "T", "mia", "fix", "main", "c1", PullRequestState.Open, true));
        found.Url.ShouldBe(location.Contains("azure", StringComparison.Ordinal) ? "https://dev.azure.com/o/p/_git/r/pullrequest/7" : "https://web/7");
        found.Changed.ShouldBe(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task GitHub_NamesTheOwnerOfACopy_AndAsksWithoutAnEmptyKey()
    {
        var host = new Host { Answers = { ["https://api.github.com/repos/o/r/pulls"] = """[{"number":8,"title":"T","head":{"ref":"main","label":"tom:main","repo":{"full_name":"tom/r"}},"base":{"ref":"main","repo":{"full_name":"o/r"}},"state":"closed","merged_at":"2027-01-01T10:00:00Z"}]""" } };
        var found = (await Requests(host).ListAsync(Repository("https://github.com/o/r"), this.token))!.Single();

        (found.From, found.State).ShouldBe(("tom:main", PullRequestState.Merged));
        host.Authorizations.ShouldAllBe(a => a == null);
    }

    [Fact]
    public async Task AServerWithoutPullRequests_HasNone() =>
        (await Requests(new Host()).ListAsync(Repository("https://git.example/r.git"), this.token)).ShouldBeNull();

    [Fact]
    public async Task Desk_AsksOnce_AndLooksAgainOnlyAtWhatMoves()
    {
        var time = new Clock();
        var host = Substitute.For<IPullRequestList>();
        PullRequestInfo Pull(string id, string commit, PullRequestState state = PullRequestState.Open) => new(id, "T", "u", "mia", "fix", "main", commit, state, false, time.Now);
        var (moving, still, closed) = (Pull("1", "a"), Pull("2", "b"), Pull("3", "c", PullRequestState.Closed));
        host.ListAsync(Arg.Any<RunRepository>(), Arg.Any<CancellationToken>()).Returns([moving, still, closed]);
        host.LookAsync(Arg.Any<RunRepository>(), Arg.Any<PullRequestInfo>(), Arg.Any<CancellationToken>()).Returns(c => new PullRequestView(
            c.Arg<PullRequestInfo>(), new CheckReport(c.Arg<PullRequestInfo>().Id == "1" ? CheckState.Pending : CheckState.Passed, string.Empty), null));
        var desk = new PullRequestDesk(host, time);
        var repository = new ProjectRepository { Id = Guid.NewGuid(), Name = "r", Location = "https://github.com/o/r" };

        await Task.WhenAll(desk.ReadAsync(repository, this.token), desk.ReadAsync(repository, this.token));
        var page = await desk.ReadAsync(repository, this.token);
        page.PullRequests.Select(p => p.Checks?.State).ShouldBe([CheckState.Pending, CheckState.Passed, null]);
        await host.Received(1).ListAsync(Arg.Any<RunRepository>(), Arg.Any<CancellationToken>());

        time.Now += TimeSpan.FromSeconds(31);
        await desk.ReadAsync(repository, this.token);
        await host.Received(2).LookAsync(Arg.Any<RunRepository>(), Arg.Is<PullRequestInfo>(p => p.Id == "1"), Arg.Any<CancellationToken>());
        await host.Received(1).LookAsync(Arg.Any<RunRepository>(), Arg.Is<PullRequestInfo>(p => p.Id == "2"), Arg.Any<CancellationToken>());
        await host.DidNotReceive().LookAsync(Arg.Any<RunRepository>(), Arg.Is<PullRequestInfo>(p => p.Id == "3"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Desk_TellsTheProblem_AndWaitsBeforeItAsksAgain()
    {
        var time = new Clock();
        var host = Substitute.For<IPullRequestList>();
        host.ListAsync(Arg.Any<RunRepository>(), Arg.Any<CancellationToken>()).Returns<Task<IReadOnlyList<PullRequestInfo>?>>(_ => throw new InvalidOperationException("No access."));
        var desk = new PullRequestDesk(host, time);
        var repository = new ProjectRepository { Id = Guid.NewGuid(), Name = "r", Location = "https://github.com/o/r" };

        (await desk.ReadAsync(repository, this.token)).Problem.ShouldBe("No access.");
        time.Now += TimeSpan.FromSeconds(31);
        await desk.ReadAsync(repository, this.token);
        await host.Received(1).ListAsync(Arg.Any<RunRepository>(), Arg.Any<CancellationToken>());
    }

    private static RunRepository Repository(string location) => RunRepository.Of(Guid.Empty, new ProjectRepository
    {
        Name = "r", Location = location,
        SourceType = new Uri(location) switch
        {
            { Host: "github.com" } => RepositorySourceType.GitHub, { Host: "gitlab.com" } => RepositorySourceType.GitLab, { Host: "dev.azure.com" } => RepositorySourceType.AzureDevOps,
            { Host: "bitbucket.org" } or { AbsolutePath: "/scm/o/r.git" } => RepositorySourceType.Bitbucket, { Host: "code.example" } => RepositorySourceType.Gitea, _ => RepositorySourceType.Git,
        },
    });

    private static PullRequests Requests(Host host, ConnectionKind? kind = null)
    {
        var connections = Substitute.For<IConnectionStore>();
        connections.ListAsync(Arg.Any<CancellationToken>()).Returns(kind is { } k ? [new Connection { Kind = k, Address = "https://code.example" }] : []);
        return new PullRequests(host, Options.Create(new PullRequestOptions()), connections);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    private sealed class Host : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, string> Answers { get; } = [];

        public List<string?> Authorizations { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Authorizations.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(this.Answers.TryGetValue(request.RequestUri!.GetLeftPart(UriPartial.Path), out var json)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(request.RequestUri.ToString()) });
        }
    }
}
