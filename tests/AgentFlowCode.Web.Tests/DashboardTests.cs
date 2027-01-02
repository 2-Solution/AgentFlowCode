namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>What matters now, and nothing else (issue #87).</summary>
public sealed class DashboardTests : IDisposable
{
    private const string Shop = "00000000-0000-0000-0000-000000000001", Live = "00000000-0000-0000-0000-000000000002", Task = "00000000-0000-0000-0000-000000000003";
    private readonly BunitContext context = new();
    private readonly Backend backend = new();

    public DashboardTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
    }

    public void Dispose() => this.context.Dispose();

    private void Answer(string runs, int finished = 0) => this.backend.Answers["GET api/dashboard"] = $$"""
        {"needsYou":[{{runs}}],"running":[],"done":[],"days":[{"day":"2027-01-01","finished":{{finished}},"failed":1},{"day":"2027-01-02","finished":0,"failed":0}],
         "projects":[{"id":"{{Shop}}","name":"Shop","toDo":3,"inProgress":1,"done":4,"running":0,"needsYou":1,"stages":[{"id":"{{Live}}","name":"live","isWatched":true,"commit":"abcdef1234567","title":"Cart","at":"2027-01-01T10:00:00Z"}]}]}
        """;

    [Fact]
    public void WhatNeedsAPerson_ComesFirst_WithTheWayThere()
    {
        this.Answer($$$"""{"runId":"{{{Live}}}","taskId":"{{{Task}}}","title":"Cart loses items","project":"Shop","run":{"state":"WaitingForUser","step":"Approve","since":"2027-01-01T10:00:00Z"}}""", 2);
        this.backend.Answers[$"GET api/projects/{Shop}/stages/{Live}/state"] = """{"isHealthy":false,"version":null,"details":"does not answer"}""";
        this.backend.Answers["GET api/connections"] = """{"connections":[],"mayShare":true}""";

        var cut = this.context.Render<Dashboard>();

        cut.WaitForAssertion(() => cut.Find("h2").TextContent.ShouldBe("Needs you 2"));
        cut.FindAll(".dash-row").Select(r => r.GetAttribute("href")).ShouldBe([$"projects/{Shop}/stages", $"tasks/{Task}?run={Live}"]);
        cut.Find(".dash-progress").TextContent.ShouldContain("4 done, 1 in progress, 3 to do");
        cut.FindAll(".dash-tip").Select(t => t.TextContent).ShouldBe(["Fri 1 Jan 2 finished, 1 failed", "Sat 2 Jan 0 finished, 0 failed"]);
    }

    [Fact]
    public void AProject_ShowsItsOpenPullRequests_WithWhatHoldsThemUp()
    {
        this.Answer(string.Empty);
        this.backend.Answers["GET api/connections"] = """{"connections":[],"mayShare":true}""";
        this.backend.Answers[$"GET api/projects/{Shop}/pull-requests"] = $$"""
            [{"repositoryId":"{{Live}}","repository":"web","problem":null,"pullRequests":[
              {"id":"7","title":"Cart","url":"https://code.example/7","author":"ada","from":"cart","to":"main","state":"Open","isDraft":false,"changed":"2027-01-01T10:00:00Z","checks":"Failed","review":"Approved"},
              {"id":"6","title":"Old","url":"https://code.example/6","author":"ada","from":"old","to":"main","state":"Merged","isDraft":false,"changed":"2027-01-01T09:00:00Z"}]}]
            """;

        var cut = this.context.Render<Dashboard>(p => p.Add(d => d.ProjectId, Guid.Parse(Shop)));

        cut.WaitForAssertion(() => cut.FindAll(".dash-row").ShouldHaveSingleItem().TextContent.ShouldContain("Checks failed"));
        cut.Find(".dash-row").GetAttribute("href").ShouldBe("https://code.example/7");
    }

    [Fact]
    public void WhatIsInOrder_TakesNoRoom()
    {
        this.Answer(string.Empty);

        var cut = this.context.Render<Dashboard>(p => p.Add(d => d.ProjectId, Guid.Parse(Shop)));

        cut.Find(".dash-calm").TextContent.ShouldBe("Nothing waits for you.");
        cut.FindAll(".dash-row, .dash-project").ShouldBeEmpty();
        cut.FindAll(".dash-pair h2").Select(h => h.TextContent).ShouldBe(["Progress", "Stages"]);
    }

    /// <summary>Issue #92: who works on what, who is free, and what waits.</summary>
    [Fact]
    public void Runners_ShowTheirWork_AndWhatWaits()
    {
        const string Run = $$$"""{"runId":"{{{Live}}}","taskId":"{{{Task}}}","title":"Cart loses items","project":"Shop","run":{"state":"Running","step":"Build","since":"2027-01-01T10:00:00Z"}}""";
        this.Answer(string.Empty);
        this.backend.Answers["GET api/dashboard"] = this.backend.Answers["GET api/dashboard"].Replace("\"projects\":", $$"""
            "runners":[
              {"id":null,"name":"Built-in runner","labels":["linux"],"state":"Ready","since":null,"work":[{"run":{{Run}},"workflow":"Ticket to pull request","since":"2027-01-01T10:00:00Z"}],"elsewhere":0,"isMissed":false},
              {"id":"{{Shop}}","name":"office","labels":["windows"],"state":"Gone","since":"2027-01-01T10:00:00Z","work":[],"elsewhere":0,"isMissed":true}],
            "waiting":[{"run":{{Run}},"workflow":null,"since":"2027-01-01T10:00:00Z","reason":"no connected runner has: windows"}],
            "projects":
            """);

        var cut = this.context.Render<Dashboard>();

        cut.Find("h2").TextContent.ShouldBe("Needs you 1");
        cut.Find(".dash-row").TextContent.ShouldContain("office");
        var runners = cut.FindAll(".dash-runner");
        runners[0].ClassList.ShouldContain("is-busy");
        runners[0].QuerySelector("a")!.GetAttribute("href").ShouldBe($"tasks/{Task}?run={Live}");
        runners[0].TextContent.ShouldContain("Ticket to pull request \u00b7 Build");
        runners[1].TextContent.ShouldContain("Not connected, last seen");
        cut.FindAll(".dash-row").Last().TextContent.ShouldContain("waits: no connected runner has: windows");
    }
}
