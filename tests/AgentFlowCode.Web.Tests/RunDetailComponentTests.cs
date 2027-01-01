using Microsoft.Extensions.DependencyInjection;

namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the run page (ADR 0030): the live canvas with the question
/// dialog over it, the activity panel, the details and the live updates.
/// </summary>
public sealed class RunDetailComponentTests
{
    private static readonly Guid TaskId = Guid.Parse("00000000-0000-0000-0000-000000000020");
    private static readonly Guid RunId = Guid.Parse("00000000-0000-0000-0000-000000000021");

    private readonly StubRunHttpHandler handler = new();
    private readonly RecordingRunEventClient events = new();

    [Fact]
    public void Page_ShowsTheRunAndFollowsTheLiveStep()
    {
        var cut = this.RenderPage();

        cut.FindAll(".flow-view").Count.ShouldBe(1);
        cut.FindAll(".wf-node").Count.ShouldBe(2);
        cut.Find(".status-pill").TextContent.ShouldContain("Implementer running");
        cut.Find(".act .dtitle").TextContent.ShouldBe("Implementer");
        cut.FindAll(".activity-row").Count.ShouldBe(2);
    }

    [Fact]
    public void Page_ConnectsBeforeItJoinsTheRun()
    {
        // Issue #17 regression: joining on a closed connection did nothing,
        // so the first view of a run got no live events.
        this.RenderPage();

        this.events.Calls.ShouldBe(["connect", $"join {RunId}"]);
    }

    [Fact]
    public void RunEvent_UpdatesThePageWithoutAReload()
    {
        var cut = this.RenderPage();

        this.handler.Responses[RunPath] = RunJson(withOpenQuestion: true);
        this.events.Send(RunId);

        cut.WaitForAssertion(() => cut.Find(".task-layout .question-dialog").TextContent.ShouldContain("Proceed with the plan?"));
        cut.Find(".flow-viewport").HasAttribute("inert").ShouldBeTrue();
    }

    [Fact]
    public void RunEvent_OfAnotherRun_IsIgnored()
    {
        this.RenderPage();
        var before = this.handler.Requests;

        this.events.Send(Guid.NewGuid());

        this.handler.Requests.ShouldBe(before);
    }

    [Fact]
    public void LostAnswer_ShowsTheReason()
    {
        // Issue #17 regression: the page showed the words "AnswerError".
        var cut = this.RenderPage(withOpenQuestion: true);

        cut.Find(".dc-branch").Click();

        cut.WaitForAssertion(() => cut.Find(".question-dialog [role=alert]").TextContent.ShouldContain("no longer active"));
    }

    [Fact]
    public void Details_ShowTheStepAndTheEventLog()
    {
        var cut = this.RenderPage();
        cut.FindAll(".details-drawer").ShouldBeEmpty();

        cut.FindAll(".task-head__actions button")[0].Click();
        cut.FindAll(".details-drawer .tabs button").Single(b => b.TextContent == "Events").Click();

        cut.FindAll(".event-log .event-row").Count.ShouldBe(2);
    }

    [Fact]
    public void ApiWithoutAnswer_KeepsThePageAlive()
    {
        this.handler.IsDown = true;

        this.RenderPage().Markup.ShouldContain("the API did not answer");
    }

    private static string RunPath => $"api/tasks/{TaskId}/runs/latest";

    private IRenderedComponent<RunDetail> RenderPage(bool withOpenQuestion = false)
    {
        this.handler.Responses[RunPath] = RunJson(withOpenQuestion);
        var context = NewContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));
        context.Services.AddSingleton<RunEventClient>(this.events);
        return context.Render<RunDetail>(parameters => parameters.Add(p => p.TaskId, TaskId));
    }

    private const string OpenQuestionJson =
        """{"id": "00000000-0000-0000-0000-000000000040", "nodeId": "implementer", "prompt": "Proceed with the plan?", "choices": ["yes", "no"], "mode": "Ask", "answer": null, "askedAt": "2027-01-01T10:02:00Z", "answeredAt": null, "autoAnswered": false}""";

    private static string RunJson(bool withOpenQuestion = false) => $$"""
        {
            "id": "{{RunId}}",
            "taskId": "{{TaskId}}",
            "state": "Running",
            "currentNodeId": "implementer",
            "startedAt": "2027-01-01T10:00:00Z",
            "completedAt": null,
            "finalOutput": null,
            "errorMessage": null,
            "graph":
            {
                "workflowId": "agentflow-default",
                "title": "AgentFlow default workflow",
                "description": "desc",
                "triggerKind": "OnTaskCreated",
                "nodes":
                [
                    {"id": "architect", "title": "Architect", "role": "architect", "agentName": "architect", "harness": "stub", "hasQuestion": false, "state": "Completed", "isParallel": false},
                    {"id": "implementer", "title": "Implementer", "role": "implementer", "agentName": "implementer", "harness": "stub", "hasQuestion": false, "state": "Running", "isParallel": false}
                ],
                "edges": [{"from": "architect", "to": "implementer", "label": null, "isLoop": false}],
                "mermaid": "flowchart TD"
            },
            "nodes":
            [
                {"id": "00000000-0000-0000-0000-000000000030", "nodeId": "architect", "title": "Architect", "role": "architect", "state": "Completed", "iteration": 0, "startedAt": "2027-01-01T10:00:00Z", "completedAt": "2027-01-01T10:01:00Z", "output": "plan", "errorMessage": null},
                {"id": "00000000-0000-0000-0000-000000000031", "nodeId": "implementer", "title": "Implementer", "role": "implementer", "state": "Running", "iteration": 0, "startedAt": "2027-01-01T10:01:00Z", "completedAt": null, "output": null, "errorMessage": null}
            ],
            "questions": [
                {{(withOpenQuestion ? OpenQuestionJson : "")}}
            ],
            "events": [
                {"id": "00000000-0000-0000-0000-000000000050", "nodeId": "architect", "type": "NodeCompleted", "message": "plan written", "timestamp": "2027-01-01T10:01:00Z"},
                {"id": "00000000-0000-0000-0000-000000000051", "nodeId": "implementer", "type": "NodeStarted", "message": "implementer working", "timestamp": "2027-01-01T10:01:30Z"}
            ]
        }
        """;

    private sealed class RecordingRunEventClient() : RunEventClient(new RunEventClientOptions("http://localhost"))
    {
        public List<string> Calls { get; } = [];

        public override Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            this.Calls.Add("connect");
            return Task.CompletedTask;
        }

        public override Task JoinRunAsync(string runId, CancellationToken cancellationToken = default)
        {
            this.Calls.Add($"join {runId}");
            return Task.CompletedTask;
        }

        public void Send(Guid runId) =>
            this.Raise(new RunEventMessage(Guid.NewGuid(), runId, "implementer", "NodeStarted", "started", DateTimeOffset.UtcNow));
    }

    private sealed class StubRunHttpHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        public bool IsDown { get; set; }

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            if (this.IsDown)
            {
                throw new HttpRequestException("down");
            }

            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (this.Responses.TryGetValue(path, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(
                path.EndsWith("/answer", StringComparison.Ordinal) ? HttpStatusCode.Conflict : HttpStatusCode.NotFound));
        }
    }

    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        return context;
    }
}
