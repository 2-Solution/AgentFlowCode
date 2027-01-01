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
            : """{"nextPageToken":"n2","issues":[{"key":"SHOP-1","fields":{"summary":"a","description":"text","issuetype":{"name":"Bug"},"labels":["ui"],"parent":{"key":"SHOP-9"},"issuelinks":[{"outwardIssue":{"key":"SHOP-2"}},{"inwardIssue":{"key":"SHOP-3"}}],"status":{"statusCategory":{"key":"new"}}}}]}""";

        var result = await new JiraBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.Jira, "https://acme.atlassian.net", "SHOP"), this.token);

        result.IsComplete.ShouldBeTrue(result.State);
        result.Items.Select(i => (i.ExternalId, i.ItemTypeName, i.State)).ShouldBe([("SHOP-1", "Bug", BacklogItemState.Open), ("SHOP-2", "Task", BacklogItemState.InProgress)]);
        result.Items[0].Labels.ShouldBe(["ui"]);
        result.Items[0].ParentKey.ShouldBe("SHOP-9");
        result.Items[0].LinkKeys.ShouldBe(["SHOP-2", "SHOP-3"]);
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
    public async Task Linear_ReadsPageByPage_AndChangesByItsOwnIds()
    {
        Environment.SetEnvironmentVariable(TokenVariable, "lin_api_x");
        this.server.Posts["/graphql"] = body => body.Contains("issues(first", StringComparison.Ordinal)
            ? body.Contains("\"after\":\"c1\"", StringComparison.Ordinal)
                ? """{"data":{"issues":{"nodes":[{"identifier":"ENG-2","title":"b","state":{"type":"started"}}],"pageInfo":{"hasNextPage":false,"endCursor":"c2"}}}}"""
                : """{"data":{"issues":{"nodes":[{"identifier":"ENG-1","title":"a","labels":{"nodes":[{"name":"ui"}]},"state":{"type":"backlog"}}],"pageInfo":{"hasNextPage":true,"endCursor":"c1"}}}}"""
            : body.Contains("issue(id", StringComparison.Ordinal)
                ? """{"data":{"issue":{"id":"u1","sortOrder":5,"state":{"type":"backlog"},"labels":{"nodes":[{"id":"l1","name":"wave-1"}]},"team":{"id":"t1","states":{"nodes":[{"id":"s9","type":"completed","position":2},{"id":"s8","type":"completed","position":1}]},"labels":{"nodes":[{"id":"l1","name":"wave-1"}]}}}}}"""
                : """{"data":{"issueLabelCreate":{"success":true,"issueLabel":{"id":"l2"}},"issueUpdate":{"success":true},"commentCreate":{"success":false}}}""";
        var backlog = Backlog(BacklogSourceType.Linear, null, "ENG");

        var result = await new LinearBacklogSource(this.server).GetItemsAsync(backlog, this.token);
        (result.IsComplete, this.server.Authorization).ShouldBe((true, "lin_api_x"));
        result.Items.Select(i => (i.ExternalId, i.State)).ShouldBe([("ENG-1", BacklogItemState.Open), ("ENG-2", BacklogItemState.InProgress)]);

        this.server.Changes.Clear();
        var tracker = new Trackers(this.server).For(backlog);
        await tracker.SetStateAsync("ENG-1", BacklogItemState.Done, this.token);
        await tracker.ChangeLabelsAsync("ENG-1", ["wave-2"], ["wave-1"], this.token);
        this.server.Changes.Where(c => c.Contains("mutation", StringComparison.Ordinal)).Select(c => c[(c.IndexOf("\"variables\":", StringComparison.Ordinal) + 12)..^1]).ShouldBe(
        [
            """{"input":{"stateId":"s8"},"id":"u1"}""",
            """{"input":{"name":"wave-2","teamId":"t1"}}""",
            """{"input":{"addedLabelIds":["l2"],"removedLabelIds":["l1"]},"id":"u1"}""",
        ]);
        await Should.ThrowAsync<InvalidOperationException>(() => tracker.CommentAsync("ENG-1", "x", this.token)); // success: false
    }

    [Fact]
    public async Task Linear_RefusesWithSuccess_AndThatIsNoEmptyBacklog()
    {
        this.server.Posts["/graphql"] = _ => """{"errors":[{"message":"no"}],"data":null}""";
        var result = await new LinearBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.Linear, null, "ENG"), this.token);
        (result.Connected, result.State).ShouldBe((false, "refused"));
    }

    [Fact]
    public async Task ServiceNow_ReadsOneGroup_AndResolvesAnIncident()
    {
        var asked = string.Empty;
        this.server.Answers["GET /api/now/table/incident"] = query =>
        {
            asked = Uri.UnescapeDataString(query);
            return """{"result":[{"number":"INC1","short_description":"a","description":"","state":"2","sys_id":"s1","sys_class_name":"incident"}]}""";
        };
        var backlog = Backlog(BacklogSourceType.ServiceNow, "https://acme.service-now.com", "incident/Web team");

        var item = (await new ServiceNowBacklogSource(this.server).GetItemsAsync(backlog, this.token)).Items.ShouldHaveSingleItem();
        (item.ExternalId, item.ItemTypeName, item.State).ShouldBe(("INC1", "incident", BacklogItemState.InProgress));
        asked.ShouldContain("active=true^assignment_group.name=Web team^ORDERBY");
        this.server.Authorization.ShouldStartWith("Basic ");

        var tracker = new Trackers(this.server).For(backlog);
        await tracker.CommentAsync("INC1", "x", this.token);
        await tracker.SetStateAsync("INC1", BacklogItemState.Done, this.token);
        this.server.Changes.ShouldBe(
        [
            """PATCH /api/now/table/incident/s1 {"work_notes":"x"}""",
            """PATCH /api/now/table/incident/s1 {"state":"6","close_code":"Solution provided","close_notes":"Done with AgentFlowCode."}""",
        ]);
        (await new ServiceNowBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.ServiceNow, "https://acme.service-now.com", "incident/a^ORactive=false"), this.token))
            .State.ShouldBe("misconfigured");
    }

    /// <summary>A server that hides tickets still counts them; those must not be taken for closed.</summary>
    [Fact]
    public async Task FewerTicketsThanCounted_IsNoCompleteList()
    {
        this.server.Answers["GET /issue_statuses.json"] = _ => """{"issue_statuses":[]}""";
        this.server.Answers["GET /issues.json"] = query => query.Contains("offset=0", StringComparison.Ordinal)
            ? """{"total_count":2,"issues":[{"id":1,"subject":"a"}]}""" : """{"total_count":2,"issues":[]}""";

        var result = await new RedmineBacklogSource(this.server).GetItemsAsync(Backlog(BacklogSourceType.Redmine, "https://redmine.example", "shop"), this.token);

        (result.Connected, result.IsComplete, result.Items.Count).ShouldBe((true, false, 1));
    }

    [Fact]
    public async Task Redmine_SaysWhenItsWorkflowKeptTheStatus()
    {
        this.server.Answers["GET /issue_statuses.json"] = _ => """{"issue_statuses":[{"id":1,"name":"Neu","is_closed":false},{"id":5,"name":"Erledigt","is_closed":true}]}""";
        this.server.Answers["GET /issues/1.json"] = _ => """{"issue":{"status":{"id":1,"name":"Neu"}}}""";
        var tracker = new Trackers(this.server).For(Backlog(BacklogSourceType.Redmine, "https://redmine.example", "shop"));

        (await Should.ThrowAsync<InvalidOperationException>(() => tracker.SetStateAsync("#1", BacklogItemState.Done, this.token))).Message.ShouldContain("does not allow");
    }

    [Fact]
    public async Task AnotherSystem_IsToldWhatChanged()
    {
        this.server.Posts["/hook"] = _ => "ok"; // No data, and none is needed.
        var backlog = Backlog(BacklogSourceType.Webhook, "https://tickets.example/hook", string.Empty);
        await new Trackers(this.server).For(backlog).SetStateAsync("T-1", BacklogItemState.InProgress, this.token);
        this.server.Changes.ShouldBe([$$"""POST /hook {"backlogId":"{{backlog.Id}}","event":"state","id":"T-1","state":"inProgress"}"""]);
    }

    [Theory]
    [InlineData("New,In progress,Tested,!Closed,!Rejected", "In progress", "Closed")]
    [InlineData("Neu,Geplant,In Bearbeitung,!Abgelehnt,!Erledigt", "In Bearbeitung", "Erledigt")]
    [InlineData("A,B,!C", "B", "C")]
    public void Statuses_AreFoundByWhatTheySay(string names, string started, string finished)
    {
        var all = names.Split(',').Select(n => new TrackerStatus(n.TrimStart('!'), n.TrimStart('!'), n[0] == '!')).ToList();
        all.For(BacklogItemState.InProgress)!.Name.ShouldBe(started);
        all.For(BacklogItemState.Done)!.Name.ShouldBe(finished);
        foreach (var state in new[] { BacklogItemState.Open, BacklogItemState.InProgress, BacklogItemState.Done })
        {
            all.StateOf(all.For(state)!.Id).ShouldBe(state); // What is written is read back.
        }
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

        /// <summary>Answers to what is posted, by path; the others get "{}".</summary>
        public Dictionary<string, Func<string, string>> Posts { get; } = [];

        public List<string> Changes { get; } = [];

        public string? Authorization { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Authorization = request.Headers.TryGetValues("Authorization", out var shown) ? shown.Single() : null;
            var key = $"{request.Method} {request.RequestUri!.AbsolutePath}";
            if (request.Method != HttpMethod.Get)
            {
                var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
                this.Changes.Add($"{key} {body}");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(this.Posts.TryGetValue(request.RequestUri.AbsolutePath, out var post) ? post(body) : "{}", Encoding.UTF8, "application/json"),
                };
            }

            return this.Answers.TryGetValue(key, out var answer)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request.RequestUri.Query), Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(key) };
        }
    }
}
