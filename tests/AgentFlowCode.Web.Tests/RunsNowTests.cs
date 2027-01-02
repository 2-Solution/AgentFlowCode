namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>What waits for the person is answered where it is listed; a changed line is asked about in the chat (issue #48).</summary>
public sealed class RunsNowTests : IDisposable
{
    private const string Task = "00000000-0000-0000-0000-000000000051", Run = "00000000-0000-0000-0000-000000000052", Question = "00000000-0000-0000-0000-000000000053";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public RunsNowTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.backend.Answers["GET api/runs"] = $$"""
            {"runs":[{"runId":"{{Run}}","taskId":"{{Task}}","title":"Cart loses items","workflow":"w","startedAt":"2027-01-01T10:00:00Z","number":1,"of":1,"run":{"state":"WaitingForUser","step":"Architect","since":"2027-01-01T10:00:00Z"} }],"found":1,"all":1,"states":{},"projects":[],"workflows":[]}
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
    public void AQuestion_IsAnsweredWithOneClick()
    {
        this.backend.Answers[$"POST api/tasks/{Task}/runs/{Run}/questions/{Question}/answer"] = """{"answer":"A week","state":"Running"}""";
        var cut = this.context.Render<RunsNow>();

        cut.Find(".now-question").TextContent.ShouldBe("Keep the cart for how long?");
        cut.Find(".now-answers .btn-primary").TextContent.ShouldContain("A week");
        cut.Find(".now-answers .btn-primary").Click();

        cut.WaitForAssertion(() => this.backend.Sent.ShouldContain(s => s.StartsWith("POST", StringComparison.Ordinal) && s.Contains("A week", StringComparison.Ordinal)));
    }

    [Fact]
    public void APlan_IsSeenBeforeItIsDecided()
    {
        this.backend.Answers[$"GET api/tasks/{Task}/runs/{Run}"] = RunWith("OnBacklog");

        var cut = this.context.Render<RunsNow>();

        cut.FindAll(".now-answers button").ShouldBeEmpty();
        cut.Find(".now-more").GetAttribute("href").ShouldBe($"tasks/{Task}?run={Run}");
    }

    [Fact]
    public async Task ALine_IsAskedAbout_WithItsPlaceAndText()
    {
        this.backend.Answers[$"GET api/tasks/{Task}/runs/{Run}/change"] = """
            {"branch":"agentflow/1","base":"abc","isCut":false,"files":[{"path":"cart.cs","state":"Changed","addedLines":1,"removedLines":0,"isBinary":false,"lines":[{"kind":"@","text":"class Cart"},{"kind":"+","after":7,"text":"Keep(7);"}]}]}
            """;
        this.backend.Answers[$"GET api/tasks/{Task}/runs/{Run}/steps"] = "[]";
        this.backend.Answers["POST api/conversation"] = "{}";
        var run = await this.context.Services.GetRequiredService<ApiClient>().GetRunAsync(Guid.Parse(Task), Guid.Parse(Run), Xunit.TestContext.Current.CancellationToken);
        var cut = this.context.Render<ChangeView>(p => p.Add(c => c.Run, run!));

        cut.Find(".change-line.is-added button").Click();
        cut.Find(".change-ask input").Input("Why seven?");
        cut.Find(".change-ask").Submit();

        cut.WaitForAssertion(() => this.backend.Sent.Last(s => s.StartsWith("POST", StringComparison.Ordinal)).ShouldContain("Why seven?"));
        this.backend.Sent.Last(s => s.StartsWith("POST", StringComparison.Ordinal)).ShouldContain("cart.cs:7");
    }
}
