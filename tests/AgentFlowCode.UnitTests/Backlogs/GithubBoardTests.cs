namespace AgentFlowCode.UnitTests.Backlogs;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Backlogs;
using Shouldly;
using Xunit;

/// <summary>A project board of GitHub as a backlog (issue #64, ADR 0071).</summary>
public sealed class GithubBoardTests : IDisposable
{
    private const string TokenVariable = "AFC_TEST_BOARD_TOKEN";
    private const string Choices = """ "id":"P","field":{"id":"F","options":[{"id":"b","name":"Backlog"},{"id":"p","name":"In progress"},{"id":"r","name":"In review"},{"id":"d","name":"Done"}]} """;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly GitHub server = new();

    public GithubBoardTests() => Environment.SetEnvironmentVariable(TokenVariable, "secret");

    public void Dispose() => Environment.SetEnvironmentVariable(TokenVariable, null);

    private static ProjectBacklog Board(string? url = null) =>
        new() { SourceType = BacklogSourceType.GitHub, BaseUrl = url, ProjectKey = "orgs/acme/projects/4", TokenEnvVar = TokenVariable, WritesBack = true };

    [Theory]
    [InlineData("orgs/acme/projects/4", "orgs/acme/projects/4")]
    [InlineData("https://github.com/users/ada/projects/12/views/1?pane=issue", "users/ada/projects/12")]
    [InlineData("acme/shop", null)]
    [InlineData("orgs/acme/projects/x", null)]
    [InlineData("orgs/a\"b/projects/1", null)]
    public void AKey_NamesABoardOrARepository(string key, string? board) => GithubBoard.Read(key)?.Key.ShouldBe(board);

    [Theory]
    [InlineData("acme/shop#12", true)]
    [InlineData("#12", false)]
    [InlineData("acme/..#12", false)]
    [InlineData("acme/shop/../../user#12", false)]
    public void ATicket_NamesItsRepository(string key, bool isOne) => (GithubBoard.Issue(key) is not null).ShouldBe(isOne);

    [Fact]
    public async Task OpenIssuesOfAllRepositories_AreRead_WithTheStatusOfTheBoard()
    {
        static string Item(string repository, int number, string status, string more = "") =>
            $$$"""{"isArchived":false,"fieldValueByName":{{{status}}},"content":{"number":{{{number}}},"title":"T{{{number}}}","body":"see #9","state":"OPEN","repository":{"nameWithOwner":"{{{repository}}}"},"labels":{"nodes":[{"name":"in-progress"}]}{{{more}}}}}""";
        string Page(string next, params string[] items) =>
            """{"data":{"owner":{"projectV2":{""" + Choices + ""","items":{"pageInfo":""" + next + ""","nodes":[""" + string.Join(',', items) + "]}}}}}";
        // The first page has nothing but a draft and a pull request: that is not the end.
        this.server.Posts.Enqueue(Page("""{"hasNextPage":true,"endCursor":"c2"}""", """{"isArchived":false,"content":{}}"""));
        this.server.Posts.Enqueue(Page(
            """{"hasNextPage":false,"endCursor":null}""",
            Item("acme/shop", 1, """{"optionId":"r"}"""), Item("acme/api", 1, """{"optionId":"b"}""", ""","parent":{"number":1,"repository":{"nameWithOwner":"acme/shop"}}"""),
            Item("acme/api", 2, "null"), Item("acme/api", 3, "null").Replace("OPEN", "CLOSED", StringComparison.Ordinal)));

        var result = await new GithubBacklogSource(this.server).GetItemsAsync(Board(), this.token);

        result.IsComplete.ShouldBeTrue();
        result.Items.Select(i => (i.ExternalId, i.State, i.ParentKey)).ShouldBe(
        [
            ("acme/shop#1", BacklogItemState.InProgress, null),
            ("acme/api#1", BacklogItemState.Open, "acme/shop#1"),
            ("acme/api#2", BacklogItemState.InProgress, null), // No status: the label says it.
        ]);
        this.server.Requests[1].ShouldStartWith("POST https://api.github.com/graphql");
        this.server.Requests[1].ShouldContain("c2");
        BacklogLinks.NamedIn("see #9", "acme/shop#1").ShouldBe(["acme/shop#9"]);
        BacklogLinks.AddressOf(Board(), result.Items[0]).ShouldBe("https://github.com/acme/shop/issues/1");
    }

    [Fact]
    public async Task ABoardTheTokenMayNotRead_IsNotAnEmptyOne()
    {
        this.server.Posts.Enqueue("""{"data":{"owner":{"projectV2":null}}}""");
        (await new GithubBacklogSource(this.server).GetItemsAsync(Board(), this.token)).Connected.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, "b", BacklogItemState.Done, "d")]
    [InlineData(null, "r", BacklogItemState.InProgress, null)]
    [InlineData(null, "b", BacklogItemState.InProgress, "p")]
    [InlineData("https://ghe.example", "d", BacklogItemState.Closed, null)]
    public async Task TheState_GoesToTheIssueAndToTheBoard(string? url, string now, BacklogItemState state, string? choice)
    {
        this.server.Posts.Enqueue("""{"data":{"board":{"projectV2":{""" + Choices + """}},"repository":{"issue":{"projectItems":{"nodes":[{"id":"other","project":{"id":"X"}},{"id":"I","project":{"id":"P"},"fieldValueByName":{"optionId":""" + $"\"{now}\"" + "}}]}}}}}");
        this.server.Posts.Enqueue("""{"data":{}}""");

        await new Trackers(this.server).For(Board(url)).SetStateAsync("acme/shop#12", state, this.token);

        var rest = url is null ? "https://api.github.com/" : url + "/api/v3/";
        this.server.Requests[1].ShouldStartWith($"PATCH {rest}repos/acme/shop/issues/12 ");
        this.server.Requests.Count.ShouldBe(choice is null ? 2 : 3);
        if (choice is not null)
        {
            this.server.Requests[2].ShouldContain("""{"projectId":"P","itemId":"I","fieldId":"F","value":{"singleSelectOptionId":""" + $"\"{choice}\"");
        }
    }

    [Fact]
    public async Task WithoutAFittingStatus_TheLabelSaysIt_AndARefusalNamesTheRight()
    {
        var tracker = new Trackers(this.server).For(Board());
        this.server.Posts.Enqueue("""{"data":{"board":{"projectV2":{"id":"P","field":null}},"repository":{"issue":{"projectItems":{"nodes":[]}}}}}""");
        await tracker.SetStateAsync("acme/shop#12", BacklogItemState.InProgress, this.token);
        this.server.Requests[^1].ShouldContain("/issues/12/labels");

        this.server.Posts.Enqueue("""{"errors":[{"message":"Not with this token."}]}""");
        (await Should.ThrowAsync<InvalidOperationException>(() => tracker.SetStateAsync("acme/shop#12", BacklogItemState.Done, this.token))).Message.ShouldContain("'Projects'");
        await Should.ThrowAsync<InvalidOperationException>(() => tracker.CommentAsync("#12", "x", this.token));
    }

    private sealed class GitHub : HttpMessageHandler, IHttpClientFactory
    {
        /// <summary>Answers of GraphQL, one after the other.</summary>
        public Queue<string> Posts { get; } = [];

        public List<string> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add($"{request.Method} {request.RequestUri} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken))}");
            var answer = request.RequestUri!.AbsolutePath.EndsWith("/graphql", StringComparison.Ordinal) ? this.Posts.Dequeue() : request.Method == HttpMethod.Get ? "[]" : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
