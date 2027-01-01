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
/// Tests for the run detail page (issue #10): the run view renders exactly
/// one graph — the live canvas — and no separate node-card stack; the node
/// statuses and details live inside the graph nodes.
/// </summary>
public sealed class RunDetailComponentTests
{
    private static readonly Guid TaskId = Guid.Parse("00000000-0000-0000-0000-000000000020");
    private static readonly Guid RunId = Guid.Parse("00000000-0000-0000-0000-000000000021");

    [Fact]
    public void Render_WithRun_ShowsOneGraphAndNoNodeCardStack()
    {
        var handler = new StubRunHttpHandler();
        handler.Responses[$"api/tasks/{TaskId}/runs/latest"] = RunJson();

        using var context = NewContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost/"),
        }));
        context.Services.AddSingleton<RunEventClient>(new NoopRunEventClient());

        var cut = context.Render<RunDetail>(parameters => parameters
            .Add(p => p.TaskId, TaskId));

        // Exactly one graph: the flow canvas with both nodes; no duplicate
        // node-card stack below it.
        cut.FindAll(".flow-view").Count.ShouldBe(1);
        cut.FindAll(".flow-node").Count.ShouldBe(2);
        cut.FindAll("g.diagram-link").Count.ShouldBe(1);
        cut.FindAll(".node-card").Count.ShouldBe(0);
        cut.FindAll(".node-cards").Count.ShouldBe(0);
        cut.Markup.ShouldContain("Events");
    }

    [Fact]
    public void Render_WithOpenQuestion_QuestionIsOverlayInsideCanvasContainer()
    {
        // Issue #15 regression: the question panel sat below the canvas as a
        // full-width block and pushed the graph out of the viewport; it must
        // render inside the canvas container as the bottom-right overlay.
        var handler = new StubRunHttpHandler();
        handler.Responses[$"api/tasks/{TaskId}/runs/latest"] = RunJson(withOpenQuestion: true);

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost/"),
        }));
        context.Services.AddSingleton<RunEventClient>(new NoopRunEventClient());

        var cut = context.Render<RunDetail>(parameters => parameters
            .Add(p => p.TaskId, TaskId));

        var overlay = cut.Find(".run-canvas-overlay");
        overlay.QuerySelector(".flow-view").ShouldNotBeNull();
        var panel = overlay.QuerySelector(".run-question-overlay");
        panel.ShouldNotBeNull();
        panel!.ClassList.Contains("question-modal").ShouldBeTrue();
        // The question is no longer a sibling block after the canvas.
        cut.FindAll(".run-canvas-overlay ~ .question-modal").Count.ShouldBe(0);
        cut.FindAll(".question-modal").Count.ShouldBe(1);
    }

    [Fact]
    public void Render_EventsCard_StartsCollapsedAndTogglesOpen()
    {
        // Issue #15: the events card is a secondary, collapsible surface —
        // closed by default, the log renders after the toggle.
        var handler = new StubRunHttpHandler();
        handler.Responses[$"api/tasks/{TaskId}/runs/latest"] = RunJson();

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost/"),
        }));
        context.Services.AddSingleton<RunEventClient>(new NoopRunEventClient());

        var cut = context.Render<RunDetail>(parameters => parameters
            .Add(p => p.TaskId, TaskId));

        cut.Find(".events-card").ShouldNotBeNull();
        cut.FindAll(".event-log").Count.ShouldBe(0);
        cut.FindAll(".events-card .btn").Count.ShouldBe(1);

        cut.Find(".events-card .btn").Click();

        cut.FindAll(".event-log .event-row").Count.ShouldBe(2);
        cut.FindAll(".events-card .btn").Single().TextContent.Trim().ShouldBe("Hide");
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

    private sealed class NoopRunEventClient : RunEventClient
    {
        public NoopRunEventClient()
            : base(new RunEventClientOptions("http://localhost"))
        {
        }

        public override Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public override Task JoinRunAsync(string runId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubRunHttpHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (this.Responses.TryGetValue(path, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        return context;
    }
}
