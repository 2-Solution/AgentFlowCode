namespace AgentFlowCode.UnitTests.Backlogs;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Backlogs;
using Shouldly;
using Xunit;

/// <summary>What every connector has to hold to (issue #82, ADR 0067).</summary>
public sealed class TicketReadingTests : IDisposable
{
    private const string TokenVariable = "AFC_TEST_READING_TOKEN";
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public TicketReadingTests() => Environment.SetEnvironmentVariable(TokenVariable, "secret");

    public void Dispose() => Environment.SetEnvironmentVariable(TokenVariable, null);

    public static TheoryData<BacklogSourceType> Connectors => [.. Enum.GetValues<BacklogSourceType>().Except([BacklogSourceType.Local, BacklogSourceType.Webhook])];

    /// <summary>Address, project, a ticket, and what the tracker says: part of the address, answer.</summary>
    private static (string? Url, string Project, string Key, (string Path, string Answer)[] Answers) Case(BacklogSourceType type) => type switch
    {
        BacklogSourceType.GitHub => (null, "o/r", "#7",
        [
            ("/issues/7/comments", """[{"user":{"login":"mia"},"created_at":"2026-01-02T00:00:00Z","body":"second"},{"user":{"login":"ada"},"created_at":"2026-01-01T00:00:00Z","body":"first"}]"""),
            ("/issues/7/parent", """{"number":1,"title":"Big","state":"open","url":"https://api.github.com/repos/o/r/issues/1"}"""),
            ("/issues/7/sub_issues", """[{"number":8,"title":"Small","state":"closed","url":"https://api.github.com/repos/o/r/issues/8"},{"number":8,"title":"Elsewhere","url":"https://api.github.com/repos/o/other/issues/8"}]"""),
            ("/issues/7/dependencies/blocked_by", """[{"number":9,"title":"First this","state":"open","url":"https://api.github.com/repos/o/r/issues/9"}]"""),
            ("/issues/7", """{"number":7,"title":"Pay","state":"closed","body":"Full text","labels":[{"name":"ui"}]}"""),
        ]),
        BacklogSourceType.GitLab => (null, "g/a", "#7",
        [
            ("/issues/7/notes", """[{"author":{"name":"mia"},"created_at":"2026-01-02T00:00:00Z","body":"second"},{"system":true,"body":"changed a label"},{"author":{"name":"ada"},"created_at":"2026-01-01T00:00:00Z","body":"first"}]"""),
            ("/issues/7/links", """[{"iid":9,"project_id":5,"title":"First this","state":"opened","link_type":"is_blocked_by"},{"iid":3,"project_id":6,"link_type":"blocks"}]"""),
            ("/issues/7", """{"iid":7,"project_id":5,"title":"Pay","state":"closed","description":"Full text","labels":["ui"],"issue_type":"issue"}"""),
        ]),
        BacklogSourceType.Jira => ("https://acme.atlassian.net", "SHOP", "SHOP-7",
        [
            ("/issue/SHOP-7/comment", """{"comments":[{"author":{"displayName":"mia"},"created":"2026-01-02T00:00:00.000+0000","body":"second"},{"author":{"displayName":"ada"},"created":"2026-01-01T00:00:00.000+0000","body":"first"}]}"""),
            ("/issue/SHOP-7", """{"key":"SHOP-7","fields":{"summary":"Pay","description":"Full text","labels":["ui"],"issuetype":{"name":"Bug"},"status":{"name":"In review"},"parent":{"key":"SHOP-1","fields":{"summary":"Big"}},"subtasks":[{"key":"SHOP-8"}],"issuelinks":[{"type":{"inward":"is blocked by","outward":"blocks"},"inwardIssue":{"key":"OPS-9","fields":{"summary":"First this","status":{"name":"Open"}}}}]}}"""),
        ]),
        BacklogSourceType.AzureDevOps => (null, "org/shop", "AB#7",
        [
            ("/workItems/7/comments", """{"comments":[{"createdBy":{"displayName":"mia"},"createdDate":"2026-01-02T00:00:00Z","text":"<div>second</div>"},{"createdBy":{"displayName":"ada"},"createdDate":"2026-01-01T00:00:00Z","text":"first"}]}"""),
            ("/workitems/7", """{"id":7,"fields":{"System.Title":"Pay","System.State":"Resolved","System.WorkItemType":"Bug","System.Tags":"ui","System.Description":"<p>Full&nbsp;text</p>"},"relations":[{"rel":"System.LinkTypes.Hierarchy-Reverse","url":"https://dev.azure.com/org/_apis/wit/workItems/1"},{"rel":"System.LinkTypes.Dependency-Reverse","url":"https://dev.azure.com/org/_apis/wit/workItems/9"},{"rel":"System.LinkTypes.Hierarchy-Forward","url":"https://dev.azure.com/org/_apis/wit/workItems/8"},{"rel":"ArtifactLink","url":"vstfs:///Git/Commit/1"}]}"""),
        ]),
        BacklogSourceType.Gitea => ("https://git.example", "o/r", "#7",
        [
            ("/issues/7/comments", """[{"user":{"login":"ada"},"created_at":"2026-01-01T00:00:00Z","body":"first"},{"user":{"login":"mia"},"created_at":"2026-01-02T00:00:00Z","body":"second"}]"""),
            ("/issues/7/dependencies", """[{"number":9,"title":"First this","state":"open"}]"""),
            ("/issues/7/blocks", "[]"),
            ("/issues/7", """{"number":7,"title":"Pay","state":"closed","body":"Full text","labels":[{"name":"ui"}]}"""),
        ]),
        BacklogSourceType.Linear => (null, "SHOP", "SHOP-7",
        [
            ("comments(last", """{"data":{"issue":{"comments":{"nodes":[{"body":"first","createdAt":"2026-01-01T00:00:00Z","user":{"displayName":"ada"}},{"body":"second","createdAt":"2026-01-02T00:00:00Z","user":{"displayName":"mia"}}]}}}}"""),
            ("""number":7""", """{"data":{"issues":{"nodes":[{"identifier":"SHOP-7","title":"Pay","description":"Full text","state":{"name":"In Review"},"labels":{"nodes":[{"name":"ui"}]},"parent":{"identifier":"SHOP-1"},"children":{"nodes":[{"identifier":"SHOP-8"}]},"inverseRelations":{"nodes":[{"type":"blocks","issue":{"identifier":"SHOP-9","title":"First this","state":{"name":"Todo"}}}]}}]}}}"""),
            ("number", """{"data":{"issues":{"nodes":[]}}}"""),
        ]),
        BacklogSourceType.YouTrack => ("https://yt.example", "SHOP", "SHOP-7",
        [
            ("/issues/SHOP-7/comments", """[{"text":"first","created":1767225600000,"author":{"fullName":"ada"}},{"text":"gone","deleted":true},{"text":"second","created":1767312000000,"author":{"fullName":"mia"}}]"""),
            ("/issues/SHOP-7", """{"idReadable":"SHOP-7","summary":"Pay","description":"Full text","tags":[{"name":"ui"}],"customFields":[{"name":"State","value":{"name":"Fixed"}},{"name":"Type","value":{"name":"Bug"}}],"links":[{"direction":"INWARD","linkType":{"name":"Subtask"},"issues":[{"idReadable":"SHOP-1"}]},{"direction":"OUTWARD","linkType":{"name":"Subtask"},"issues":[{"idReadable":"SHOP-8"}]},{"direction":"INWARD","linkType":{"name":"Depend"},"issues":[{"idReadable":"SHOP-9","summary":"First this"}]}]}"""),
        ]),
        BacklogSourceType.OpenProject => ("https://op.example", "shop", "#7",
        [
            ("/work_packages/7/activities", """{"_embedded":{"elements":[{"createdAt":"2026-01-01T00:00:00Z","comment":{"raw":"first"},"_links":{"user":{"title":"ada"}}},{"createdAt":"2026-01-01T10:00:00Z","comment":{"raw":""}},{"createdAt":"2026-01-02T00:00:00Z","comment":{"raw":"second"},"_links":{"user":{"title":"mia"}}}]}}"""),
            ("/work_packages/7/relations", """{"_embedded":{"elements":[{"type":"blocks","reverseType":"blocked","_links":{"from":{"href":"/api/v3/work_packages/9","title":"First this"},"to":{"href":"/api/v3/work_packages/7"}}}]}}"""),
            ("/work_packages/7", """{"id":7,"subject":"Pay","description":{"raw":"Full text"},"_links":{"type":{"title":"Bug"},"status":{"title":"Closed"},"parent":{"href":"/api/v3/work_packages/1","title":"Big"},"children":[{"href":"/api/v3/work_packages/8","title":"Small"}]}}"""),
        ]),
        BacklogSourceType.Redmine => ("https://rm.example", "shop", "#7",
        [
            ("include=journals", """{"issue":{"id":7,"journals":[{"user":{"name":"ada"},"created_on":"2026-01-01T00:00:00Z","notes":"first"},{"notes":""},{"user":{"name":"mia"},"created_on":"2026-01-02T00:00:00Z","notes":"second"}]}}"""),
            ("/issues/7.json", """{"issue":{"id":7,"subject":"Pay","description":"Full text","tracker":{"name":"Bug"},"status":{"name":"Closed"},"parent":{"id":1},"children":[{"id":8,"subject":"Small"}],"relations":[{"issue_id":9,"issue_to_id":7,"relation_type":"blocks"}]}}"""),
        ]),
        BacklogSourceType.ServiceNow => ("https://sn.example", "incident", "INC7",
        [
            ("/sys_journal_field", """{"result":[{"value":"second","sys_created_by":"mia","sys_created_on":"2026-01-02 00:00:00"},{"value":"first","sys_created_by":"ada","sys_created_on":"2026-01-01 00:00:00"}]}"""),
            ("parent=abc", """{"result":[{"number":{"display_value":"INC8"},"short_description":{"display_value":"Small"}}]}"""),
            ("number%3DINC7", """{"result":[{"sys_id":{"value":"abc"},"number":{"display_value":"INC7"},"short_description":{"display_value":"Pay"},"description":{"display_value":"Full text"},"state":{"display_value":"Resolved","value":"6"},"sys_class_name":{"value":"incident"},"parent":{"display_value":"INC1","value":"def"}}]}"""),
            ("/incident", """{"result":[]}"""),
        ]),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A new connector needs a case here."),
    };

    [Theory]
    [MemberData(nameof(Connectors))]
    public async Task Every_ReadsATicket_ItsLinksAndComments(BacklogSourceType type)
    {
        var (url, project, key, answers) = Case(type);
        var tracker = new Trackers(new Server(answers)).ForReading(new ProjectBacklog { SourceType = type, BaseUrl = url, ProjectKey = project, TokenEnvVar = TokenVariable });

        var ticket = (await tracker.ReadAsync(key, this.token)).ShouldNotBeNull();

        (ticket.Key, ticket.Title, ticket.Text?.Replace('\u00a0', ' ')).ShouldBe((key, "Pay", "Full text"));
        ticket.Status.ShouldNotBeNullOrEmpty();
        ticket.Labels.ShouldBe(type.Can(TrackerAbility.Labels) ? ["ui"] : []);
        ticket.Links.Any(l => l.Kind == TicketLinkKind.BlockedBy && l.Key.EndsWith('9')).ShouldBe(type.Can(TrackerAbility.LinkKinds));
        ticket.Links.Any(l => l.Kind == TicketLinkKind.Parent && l.Key.EndsWith('1')).ShouldBe(type.Can(TrackerAbility.Parents));
        ticket.Links.Count(l => l.Kind == TicketLinkKind.Child).ShouldBe(type.Can(TrackerAbility.Parents) ? 1 : 0);

        type.Can(TrackerAbility.ReadComments).ShouldBeTrue();
        (await tracker.CommentsAsync(key, this.token)).Select(c => (c.By, c.Text)).ShouldBe([("ada", "first"), ("mia", "second")]);
    }

    [Theory]
    [MemberData(nameof(Connectors))]
    public async Task Every_SaysWhenATicketIsNotThere(BacklogSourceType type)
    {
        var (url, project, key, answers) = Case(type);
        var tracker = new Trackers(new Server(answers)).ForReading(new ProjectBacklog { SourceType = type, BaseUrl = url, ProjectKey = project, TokenEnvVar = TokenVariable });

        (await tracker.ReadAsync(key.Replace("7", "555", StringComparison.Ordinal), this.token)).ShouldBeNull();
    }

    [Fact]
    public async Task APublicTracker_IsReadWithoutAToken()
    {
        var server = new Server(Case(BacklogSourceType.GitHub).Answers);
        var backlog = new ProjectBacklog { SourceType = BacklogSourceType.GitHub, ProjectKey = "o/r" };

        (await new Trackers(server).ForReading(backlog).ReadAsync("#7", this.token)).ShouldNotBeNull();

        server.Authorized.ShouldBe(0);
        Should.Throw<InvalidOperationException>(() => new Trackers(server).For(backlog));
    }

    [Fact]
    public void WhatIsMissing_HasAReplacement_OrIsNotOffered()
    {
        foreach (var type in Enum.GetValues<BacklogSourceType>())
        {
            type.Can(TrackerAbility.Labels).ShouldBe(type.HasLabels(), type.ToString());
            type.Missing().Where(a => type.InsteadOf(a) is null).ShouldBeSubsetOf([TrackerAbility.ReadComments, TrackerAbility.WriteComment], type.ToString());
        }
    }

    private sealed class Server((string Path, string Answer)[] answers) : HttpMessageHandler, IHttpClientFactory
    {
        public int Authorized { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Authorized += request.Headers.Authorization is null ? 0 : 1;
            var asked = request.RequestUri!.AbsoluteUri + (request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            var found = answers.FirstOrDefault(a => asked.Contains(a.Path, StringComparison.Ordinal)).Answer;
            return new HttpResponseMessage(found is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(found ?? "{}", Encoding.UTF8, "application/json") };
        }
    }
}
