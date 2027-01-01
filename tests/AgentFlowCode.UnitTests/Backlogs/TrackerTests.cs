namespace AgentFlowCode.UnitTests.Backlogs;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Backlogs;
using Shouldly;
using Xunit;

/// <summary>Reading Jira and GitLab, writing to all four trackers (issue #27, ADR 0045).</summary>
public sealed class TrackerTests : IDisposable
{
    private const string TokenVariable = "AFC_TEST_TRACKER_TOKEN";
    private readonly Recorder server = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public TrackerTests() => Environment.SetEnvironmentVariable(TokenVariable, "me@example.invalid:secret");

    public void Dispose() => Environment.SetEnvironmentVariable(TokenVariable, null);

    private static ProjectBacklog Backlog(BacklogSourceType type, string? url, string key) =>
        new() { SourceType = type, BaseUrl = url, ProjectKey = key, TokenEnvVar = TokenVariable, WritesBack = true };

    [Fact]
    public async Task JiraCloud_ReadsPageByPage()
    {
        this.server.Answers["GET /rest/api/2/search/jql"] = request => request.Contains("nextPageToken=n2", StringComparison.Ordinal)
            ? """{"issues":[{"key":"SHOP-2","fields":{"summary":"b","status":{"statusCategory":{"key":"indeterminate"}}}}]}"""
            : """{"nextPageToken":"n2","issues":[{"key":"SHOP-1","fields":{"summary":"a","description":"text","issuetype":{"name":"Bug"},"labels":["ui"],"status":{"statusCategory":{"key":"new"}}}}]}""";

        var result = await new JiraBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.Jira, "https://acme.atlassian.net", "SHOP"), this.token);

        result.IsComplete.ShouldBeTrue(result.State);
        result.Items.Select(i => (i.ExternalId, i.ItemTypeName, i.State)).ShouldBe([("SHOP-1", "Bug", BacklogItemState.Open), ("SHOP-2", "Task", BacklogItemState.InProgress)]);
        result.Items[0].Labels.ShouldBe(["ui"]);
        this.server.Authorization.ShouldStartWith("Basic ");
    }

    [Fact]
    public async Task JiraDataCenter_UsesTheOldSearch_AndABearerToken()
    {
        Environment.SetEnvironmentVariable(TokenVariable, "pat");
        this.server.Answers["GET /jira/rest/api/2/search"] = _ => """{"total":1,"issues":[{"key":"SHOP-1","fields":{"summary":"a"}}]}""";

        var result = await new JiraBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.Jira, "https://own.example/jira/", "SHOP"), this.token);

        result.Items.ShouldHaveSingleItem().Title.ShouldBe("a");
        this.server.Authorization.ShouldBe("Bearer pat");
    }

    [Theory]
    [InlineData("SHOP\" OR project = \"X")]
    [InlineData("")]
    public async Task Jira_TakesOnlyAKeyIntoItsQuery(string key) =>
        (await new JiraBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.Jira, "https://acme.atlassian.net", key), this.token)).State.ShouldBe("misconfigured");

    [Fact]
    public async Task GitLab_ReadsIssues()
    {
        this.server.Answers["GET /api/v4/projects/group%2Fsub%2Fapp/issues"] = _ => """[{"iid":7,"title":"a","state":"opened","labels":["in-progress"],"issue_type":"task"}]""";

        var result = await new GitLabBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.GitLab, null, "group/sub/app"), this.token);

        var item = result.Items.ShouldHaveSingleItem();
        (item.ExternalId, item.ItemTypeName, item.State).ShouldBe(("#7", "Task", BacklogItemState.InProgress));
    }

    [Fact]
    public async Task GitHub_Writes()
    {
        this.server.Answers["GET /repos/o/r/issues/12/labels"] = _ => """[{"name":"wave-1"},{"name":"in-progress"}]""";
        var tracker = new Trackers(this.server).For(Backlog(BacklogSourceType.GitHub, "https://github.com", "o/r"));

        await tracker.CommentAsync("#12", "hello", this.token);
        await tracker.ChangeLabelsAsync("#12", ["wave-2"], ["wave-1", "not-there"], this.token);
        await tracker.SetStateAsync("#12", BacklogItemState.Done, this.token);
        (await tracker.OrderAsync(["#12", "#13"], this.token)).ShouldBeFalse();

        this.server.Changes.ShouldBe(
        [
            """POST /repos/o/r/issues/12/comments {"body":"hello"}""",
            "DELETE /repos/o/r/issues/12/labels/wave-1 ",
            """POST /repos/o/r/issues/12/labels {"labels":["wave-2"]}""",
            """PATCH /repos/o/r/issues/12 {"state":"closed"}""",
            "DELETE /repos/o/r/issues/12/labels/in-progress ",
        ]);
    }

    [Fact]
    public async Task GitLab_Writes()
    {
        this.server.Answers["GET /api/v4/projects/g%2Fa/issues/1"] = _ => """{"id":101,"state":"opened"}""";
        this.server.Answers["GET /api/v4/projects/g%2Fa/issues/2"] = _ => """{"id":102,"state":"opened"}""";
        var tracker = new Trackers(this.server).For(Backlog(BacklogSourceType.GitLab, "https://gitlab.example", "g/a"));

        await tracker.SetStateAsync("#1", BacklogItemState.Done, this.token);
        await tracker.SetStateAsync("#1", BacklogItemState.InProgress, this.token);
        await tracker.OrderAsync(["#2", "#1"], this.token);

        this.server.Changes.ShouldBe(
        [
            """PUT /api/v4/projects/g%2Fa/issues/1 {"remove_labels":"in-progress","state_event":"close"}""",
            """PUT /api/v4/projects/g%2Fa/issues/1 {"add_labels":"in-progress"}""",
            """PUT /api/v4/projects/g%2Fa/issues/1/reorder {"move_after_id":102}""",
        ]);
    }

    [Fact]
    public async Task Jira_TakesTheWayToAStatusOfThatKind()
    {
        this.server.Answers["GET /rest/api/2/issue/S-1"] = _ => """{"fields":{"status":{"name":"Open","statusCategory":{"key":"new"}}}}""";
        this.server.Answers["GET /rest/api/2/issue/S-1/transitions"] = _ => """{"transitions":[{"id":"11","to":{"statusCategory":{"key":"indeterminate"}}},{"id":"31","to":{"statusCategory":{"key":"done"}}}]}""";
        var tracker = new Trackers(this.server).For(Backlog(BacklogSourceType.Jira, "https://acme.atlassian.net", "S"));

        await tracker.SetStateAsync("S-1", BacklogItemState.Open, this.token); // It is open already.
        await tracker.SetStateAsync("S-1", BacklogItemState.Done, this.token);
        await tracker.ChangeLabelsAsync("S-1", ["wave-2"], ["wave-1"], this.token);
        await tracker.OrderAsync(["S-3", "S-1", "S-2"], this.token);

        this.server.Changes.ShouldBe(
        [
            """POST /rest/api/2/issue/S-1/transitions {"transition":{"id":"31"}}""",
            """PUT /rest/api/2/issue/S-1 {"update":{"labels":[{"add":"wave-2"},{"remove":"wave-1"}]}}""",
            """PUT /rest/agile/1.0/issue/rank {"issues":["S-1","S-2"],"rankAfterIssue":"S-3"}""",
        ]);
    }

    [Fact]
    public async Task AzureDevOps_Writes()
    {
        this.server.Answers["GET /o/p/_apis/wit/workitems/1"] = _ => """{"fields":{"System.WorkItemType":"User Story","System.State":"New","System.Tags":"ui; wave-1","Microsoft.VSTS.Common.StackRank":20}}""";
        this.server.Answers["GET /o/p/_apis/wit/workitems/2"] = _ => """{"fields":{"System.WorkItemType":"Bug","System.State":"New","Microsoft.VSTS.Common.StackRank":10}}""";
        this.server.Answers["GET /o/p/_apis/wit/workitemtypes/User%20Story/states"] = _ => """{"value":[{"name":"New","category":"Proposed"},{"name":"Closed","category":"Completed"}]}""";
        var tracker = new Trackers(this.server).For(Backlog(BacklogSourceType.AzureDevOps, null, "o/p/team"));

        await tracker.SetStateAsync("AB#1", BacklogItemState.Done, this.token);
        await tracker.ChangeLabelsAsync("AB#1", ["wave-2"], ["wave-1"], this.token);
        await tracker.CommentAsync("AB#1", "<b>\nx", this.token);
        await tracker.OrderAsync(["AB#1", "AB#2"], this.token);

        this.server.Changes.Select(c => c[(c.IndexOf('{') + 1)..^2]).ShouldBe(
        [
            "\"op\":\"add\",\"path\":\"/fields/System.State\",\"value\":\"Closed\"",
            "\"op\":\"add\",\"path\":\"/fields/System.Tags\",\"value\":\"ui; wave-2\"",
            "\"op\":\"add\",\"path\":\"/fields/System.History\",\"value\":\"\\u0026lt;b\\u0026gt;\\u003Cbr\\u003Ex\"",
            "\"op\":\"add\",\"path\":\"/fields/Microsoft.VSTS.Common.StackRank\",\"value\":10",
            "\"op\":\"add\",\"path\":\"/fields/Microsoft.VSTS.Common.StackRank\",\"value\":20",
        ]);
    }

    [Fact]
    public void WithoutAToken_NothingIsWritten()
    {
        Environment.SetEnvironmentVariable(TokenVariable, null);
        Should.Throw<InvalidOperationException>(() => new Trackers(this.server).For(Backlog(BacklogSourceType.GitHub, null, "o/r"))).Message.ShouldContain("needs a token");
    }

    private sealed class Recorder : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, Func<string, string>> Answers { get; } = [];

        public List<string> Changes { get; } = [];

        public string? Authorization { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Authorization = request.Headers.Authorization?.ToString();
            var key = $"{request.Method} {request.RequestUri!.AbsolutePath}";
            if (request.Method != HttpMethod.Get)
            {
                this.Changes.Add($"{key} {(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken))}");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            }

            return this.Answers.TryGetValue(key, out var answer)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request.RequestUri.Query), Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(key) };
        }
    }
}
