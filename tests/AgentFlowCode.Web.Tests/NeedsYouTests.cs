namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Layout;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>What does not go on without a person has one page, and the header tells of it (issue #122).</summary>
public sealed class NeedsYouTests : IDisposable
{
    private const string Task = "00000000-0000-0000-0000-000000000051", Run = "00000000-0000-0000-0000-000000000052", Question = "00000000-0000-0000-0000-000000000053";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public NeedsYouTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.context.Services.AddScoped<NeedsYou>();
        this.backend.Answers["GET api/needs-you"] = $$"""
            {"runs":[{"runId":"{{Run}}","taskId":"{{Task}}","title":"Cart loses items","project":"Shop","run":{"state":"WaitingForUser","step":"Architect","since":"2027-01-01T10:00:00Z"} },
                     {"runId":"{{Question}}","taskId":"{{Task}}","title":"Old one","project":"Shop","run":{"state":"Failed","step":null,"since":"2027-01-01T10:00:00Z"} }],
             "broken":[{"kind":"stage","id":"{{Run}}","name":"live","projectId":"{{Task}}","project":"Shop","since":"2027-01-01T10:00:00Z"}]}
            """;
        this.backend.Answers[$"GET api/tasks/{Task}/runs/{Run}"] = RunWith("OnTaskCreated");
    }

    public void Dispose() => this.context.Dispose();

    private static string RunWith(string trigger) => $$"""
        {"id":"{{Run}}","taskId":"{{Task}}","state":"WaitingForUser","createdAt":"2027-01-01T10:00:00Z","nodeRuns":[],"events":[],
         "graph":{"workflowId":"w","title":"W","description":"","triggerKind":"{{trigger}}","edges":[],"mermaid":"","nodes":[{"id":"architect","title":"Architect","role":"architect","agentName":"a","harness":"stub","hasQuestion":true,"state":"WaitingForUser"}]},
         "questions":[{"id":"{{Question}}","nodeId":"architect","prompt":"Keep the cart for how long?","choices":["A day","A week"],"mode":"ask","askedAt":"2027-01-01T10:00:00Z","autoAnswered":false,"recommendedChoice":"A week"}]}
        """;

    [Fact]
    public void AQuestion_IsAnsweredHere_AndTheHeaderKnowsAtOnce()
    {
        this.backend.Answers[$"POST api/tasks/{Task}/runs/{Run}/questions/{Question}/answer"] = """{"answer":"A week","state":"Running"}""";
        var sign = this.context.Render<NeedsYouSign>();
        var cut = this.context.Render<NeedsYouPage>();

        sign.WaitForAssertion(() => sign.Find(".af-todo").GetAttribute("title").ShouldBe("3 things need you"));
        cut.WaitForAssertion(() => cut.Find(".now-question").TextContent.ShouldBe("Keep the cart for how long?"));
        cut.FindAll(".dash-row").Select(r => r.GetAttribute("href")).ShouldBe([$"projects/{Task}/stages", $"tasks/{Task}?run={Question}"]);

        this.backend.Answers["GET api/needs-you"] = """{"runs":[],"broken":[]}""";
        cut.FindAll(".talk-choice").Single(c => c.TextContent.Contains("Recommended", StringComparison.Ordinal)).Click();

        cut.WaitForAssertion(() => cut.Find(".todo-calm").TextContent.ShouldBe("Nothing waits for you."));
        this.backend.Sent.ShouldContain(s => s.StartsWith("POST", StringComparison.Ordinal) && s.Contains("A week", StringComparison.Ordinal));
        sign.FindAll(".af-todo").ShouldBeEmpty(); // Nothing to do takes no room.
    }

    [Fact]
    public void APlan_IsSeenBeforeItIsDecided()
    {
        this.backend.Answers[$"GET api/tasks/{Task}/runs/{Run}"] = RunWith("OnBacklog");

        var cut = this.context.Render<NeedsYouPage>();

        cut.WaitForAssertion(() => cut.Find(".now-question"));
        cut.FindAll(".talk-choice").ShouldBeEmpty();
        cut.Find(".now-more").GetAttribute("href").ShouldBe($"tasks/{Task}?run={Run}");
    }
}
