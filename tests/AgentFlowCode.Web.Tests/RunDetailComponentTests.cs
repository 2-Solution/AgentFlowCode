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

    private static string RunJson() => $$"""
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
            "questions": [],
            "events": []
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
