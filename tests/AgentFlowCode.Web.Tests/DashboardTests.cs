namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>How it stands: the chosen project first, then all others (issues #87, #122).</summary>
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

    private void Answer(string running, int finished = 0) => this.backend.Answers["GET api/dashboard"] = $$"""
        {"running":[{{running}}],"done":[],"days":[{"day":"2027-01-01","finished":{{finished}},"failed":1},{"day":"2027-01-02","finished":0,"failed":0}],
         "projects":[{"id":"{{Shop}}","name":"Shop","toDo":3,"inProgress":1,"done":4,"running":0,"stages":[{"id":"{{Live}}","name":"live","isWatched":true,"commit":"abcdef1234567","title":"Cart","at":"2027-01-01T10:00:00Z"}]}]}
        """;

    /// <summary>One dashboard: another project is a row, the chosen one comes first, and what waits for a person is not here.</summary>
    [Fact]
    public void TheChosenProject_ComesFirst_ThenTheOthers()
    {
        this.Answer($$$"""{"runId":"{{{Live}}}","taskId":"{{{Task}}}","title":"Cart loses items","project":"Shop","run":{"state":"Running","step":"Build","since":"2027-01-01T10:00:00Z"}}""", 2);

        var chosen = this.Shown(Shop);
        chosen.Find("h2").TextContent.ShouldBe("Shop");
        chosen.Find(".dash-focus .dash-progress").TextContent.ShouldContain("4 done, 1 in progress, 3 to do");
        chosen.Find(".dash-focus .stage-state").TextContent.ShouldContain("live");
        chosen.FindAll(".dash-project").ShouldBeEmpty();
        chosen.FindAll(".dash-row").ShouldHaveSingleItem().GetAttribute("href").ShouldBe($"tasks/{Task}?run={Live}");
        chosen.FindAll(".dash-tip").Select(t => t.TextContent).ShouldBe(["Fri 1 Jan 2 finished, 1 failed", "Sat 2 Jan 0 finished, 0 failed"]);

        var other = this.Shown(Task);
        other.FindAll(".dash-focus").ShouldBeEmpty();
        other.Find(".dash-project .dash-name").GetAttribute("href").ShouldBe($"projects/{Shop}");
    }

    private IRenderedComponent<Dashboard> Shown(string project) => this.context.Render<Dashboard>(p => p.Add(d => d.ProjectId, Guid.Parse(project)));

    [Fact]
    public void AProject_ShowsItsOpenPullRequests_WithWhatHoldsThemUp()
    {
        this.Answer(string.Empty);
        this.backend.Answers[$"GET api/projects/{Shop}/pull-requests"] = $$"""
            [{"repositoryId":"{{Live}}","repository":"web","problem":null,"pullRequests":[
              {"id":"7","title":"Cart","url":"https://code.example/7","author":"ada","from":"cart","to":"main","state":"Open","isDraft":false,"changed":"2027-01-01T10:00:00Z","checks":"Failed","review":"Approved"},
              {"id":"6","title":"Old","url":"https://code.example/6","author":"ada","from":"old","to":"main","state":"Merged","isDraft":false,"changed":"2027-01-01T09:00:00Z"}]}]
            """;

        var cut = this.Shown(Shop);

        cut.WaitForAssertion(() => cut.FindAll(".dash-row").ShouldHaveSingleItem().TextContent.ShouldContain("Checks failed"));
        cut.Find(".dash-row").GetAttribute("href").ShouldBe("https://code.example/7");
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

        var cut = this.Shown(Shop);

        var runners = cut.FindAll(".dash-runner");
        runners[0].ClassList.ShouldContain("is-busy");
        runners[0].QuerySelector("a")!.GetAttribute("href").ShouldBe($"tasks/{Task}?run={Live}");
        runners[0].TextContent.ShouldContain("Ticket to pull request \u00b7 Build");
        runners[1].TextContent.ShouldContain("Not connected, last seen");
        cut.FindAll(".dash-row").Last().TextContent.ShouldContain("waits: no connected runner has: windows");
    }
}
