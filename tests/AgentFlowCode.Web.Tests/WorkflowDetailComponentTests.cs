using Microsoft.Extensions.DependencyInjection;

namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Regression tests for the workflow detail page (issue #2): a stored
/// workflow whose YAML does not convert to the structured spec must still
/// render the page (YAML editor usable) instead of crashing the whole
/// circuit — the graph section degrades to a hint.
/// </summary>
public sealed class WorkflowDetailComponentTests : IDisposable
{
    private static readonly Guid WorkflowId = Guid.Parse("00000000-0000-0000-0000-000000000010");

    private readonly StubWorkflowHttpHandler handler = new();

    [Fact]
    public void Render_WithUnparseableSpec_ShowsYamlEditorInsteadOfCrashing()
    {
        // The seeded AgentFlow default workflow used to fail the spec
        // endpoint (self-loop) and the graph was null: the page NRE'd on
        // Graph.Nodes and the YAML editor was unreachable.
        this.handler.Responses[$"api/workflows/{WorkflowId}"] = """
            {
                "id": "00000000-0000-0000-0000-000000000010",
                "name": "AgentFlow default workflow",
                "description": "desc",
                "version": "1.0",
                "yaml": "kind: Workflow\nid: agentflow-default\nactions: []",
                "workflowId": "agentflow-default",
                "title": "AgentFlow default workflow",
                "createdAt": "2027-01-01T10:00:00Z",
                "updatedAt": "2027-01-01T10:00:00Z",
                "graph": null
            }
            """;
        this.handler.ErrorResponses[$"api/workflows/{WorkflowId}/spec"] =
            """{"errors":["action 'architect'.question.loop.target 'architect' references neither an earlier action nor the action itself."]}""";

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler)
        {
            BaseAddress = new Uri("http://localhost/"),
        }));

        var cut = context.Render<WorkflowDetail>(parameters => parameters
            .Add(p => p.Id, WorkflowId));

        // The page renders and stays in the YAML editor mode.
        cut.Markup.ShouldContain("YAML editor");
        cut.Markup.ShouldContain("agentflow-default");
        cut.FindAll("textarea").Count.ShouldBe(1);
        cut.Markup.ShouldContain("references neither an earlier action nor the action itself");
    }

    [Fact]
    public void Render_WithGraph_ShowsNoDuplicateGraphCard()
    {
        // Issue #10: one graph per view — the workflow detail page no longer
        // renders the server-side RunGraph duplicate below the editor; the
        // graph is the canvas/preview's job (ADR 0025).
        this.handler.Responses[$"api/workflows/{WorkflowId}"] = """
            {
                "id": "00000000-0000-0000-0000-000000000010",
                "name": "AgentFlow default workflow",
                "description": "desc",
                "version": "1.0",
                "yaml": "kind: Workflow\nid: agentflow-default\n",
                "workflowId": "agentflow-default",
                "title": "AgentFlow default workflow",
                "createdAt": "2027-01-01T10:00:00Z",
                "updatedAt": "2027-01-01T10:00:00Z",
                "graph":
                {
                    "workflowId": "agentflow-default",
                    "title": "AgentFlow default workflow",
                    "description": "desc",
                    "triggerKind": "OnTaskCreated",
                    "nodes":
                    [
                        {"id": "architect", "title": "Architect", "role": "architect", "agentName": "architect", "harness": "stub", "hasQuestion": false, "state": "Pending", "isParallel": false},
                        {"id": "implementer", "title": "Implementer", "role": "implementer", "agentName": "implementer", "harness": "stub", "hasQuestion": false, "state": "Pending", "isParallel": false}
                    ],
                    "edges": [{"from": "architect", "to": "implementer", "label": null, "isLoop": false}],
                    "mermaid": "flowchart TD"
                }
            }
            """;
        this.handler.Responses[$"api/workflows/{WorkflowId}/spec"] = """
            {
                "id": "agentflow-default",
                "title": "AgentFlow default workflow",
                "description": "desc",
                "triggerKind": "OnTaskCreated",
                "inferenceDefault": null,
                "nodes":
                [
                    {"id": "architect", "title": "Architect", "agentName": "architect", "role": "architect", "harness": "stub", "inference": null, "question": null, "branches": null},
                    {"id": "implementer", "title": "Implementer", "agentName": "implementer", "role": "implementer", "harness": "stub", "inference": null, "question": null, "branches": null}
                ]
            }
            """;

        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler)
        {
            BaseAddress = new Uri("http://localhost/"),
        }));

        var cut = context.Render<WorkflowDetail>(parameters => parameters
            .Add(p => p.Id, WorkflowId));

        cut.FindAll(".flow-node").Count.ShouldBe(0);
        cut.FindAll(".node-card").Count.ShouldBe(0);
        cut.FindAll("svg.graph-svg").Count.ShouldBe(0);
        cut.Markup.ShouldContain("YAML editor");

        // Issue #33: it opens with the canvas and, next to it, the form of
        // the chosen step.
        cut.FindAll(".canvas-surface").Count.ShouldBe(1);
        cut.FindAll(".canvas-surface ~ #node-id, .wf-panel #spec-id").Count.ShouldBe(1);
        cut.FindAll("button").Single(b => b.TextContent == "Structured forms").Click();
        cut.FindAll("tr.is-clickable")[1].Click();
        cut.Find("#node-id").GetAttribute("value").ShouldBe("implementer");
        cut.FindAll("button").Single(b => b.TextContent == "Canvas").Click();
        cut.Find(".wf-panel #node-id").GetAttribute("value").ShouldBe("implementer");

        // The YAML tab shows what is not saved yet, so no preview is needed.
        this.handler.Responses["api/workflows/render"] = """{"yaml": "title: Changed", "isValid": true, "errors": []}""";
        cut.FindAll("button").ShouldNotContain(b => b.TextContent.Contains("Preview"));
        cut.Find("#node-title").Change("Changed");
        cut.FindAll("button").Single(b => b.TextContent == "YAML editor").Click();
        cut.WaitForAssertion(() => cut.Find("textarea").TextContent.ShouldBe("title: Changed"));
        cut.Markup.ShouldContain("not saved yet");
    }

    public void Dispose() => this.handler.Dispose();

    private sealed class StubWorkflowHttpHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        public Dictionary<string, string> ErrorResponses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (this.ErrorResponses.TryGetValue(path, out var error))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(error, Encoding.UTF8, "application/json"),
                });
            }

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
}
