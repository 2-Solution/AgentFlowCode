namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the run graph component (issue #2): the graph renders
/// server-side as SVG — no JavaScript interop and no CDN dependency —
/// with status classes and active-node highlighting.
/// </summary>
public sealed class RunGraphComponentTests
{
    [Fact]
    public void Render_RendersSvgWithoutJavaScriptInterop()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        // Strict mode: any JS interop call would fail the test — the SVG
        // graph must render entirely server-side.
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll("svg .graph-node").Count.ShouldBe(2);
        cut.FindAll("svg .graph-edge").Count.ShouldBe(1);
    }

    [Fact]
    public void Render_ShowsNodeCardsWithRolesAndStatuses()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".node-card").Count.ShouldBe(2);
        cut.Markup.ShouldContain("Architect");
        cut.Markup.ShouldContain("architect");
        cut.Markup.ShouldContain("Completed");
        cut.Markup.ShouldContain("state-completed");
    }

    [Fact]
    public void Render_MarksActiveNodeWithIsActiveClass()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer"));

        cut.FindAll(".graph-node.is-active").Count.ShouldBe(1);
        cut.Find(".node-card.is-active").TextContent.ShouldContain("Implementer");
    }

    [Fact]
    public void Render_RendersLoopEdgesDashedWithLabel()
    {
        var graph = CreateGraph() with
        {
            Edges =
            [
                new GraphEdgeDto("architect", "implementer", null, false),
                new GraphEdgeDto("implementer", "architect", "revise", true),
            ],
        };
        using var context = new BunitContext();

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll("svg .graph-edge-loop").Count.ShouldBe(1);
        cut.Markup.ShouldContain("revise");
    }

    [Fact]
    public void Render_RendersSelfLoopArc()
    {
        // The AgentFlow default workflow loops the architect's revise choice
        // back to the architect itself.
        var graph = CreateGraph() with
        {
            Edges = [new GraphEdgeDto("architect", "architect", "revise", true)],
        };
        using var context = new BunitContext();

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll("svg .graph-edge-loop").Count.ShouldBe(1);
    }

    private static GraphDto CreateGraph() => new(
        WorkflowId: "sample-1",
        Title: "Architect -> Implementer",
        Description: "Test graph",
        TriggerKind: "OnTaskCreated",
        Nodes:
        [
            new GraphNodeDto("architect", "Architect", "architect", "architect", "stub", false, "Completed"),
            new GraphNodeDto("implementer", "Implementer", "implementer", "implementer", "stub", true, "Running"),
        ],
        Edges: [new GraphEdgeDto("architect", "implementer", null, false)],
        Mermaid: "flowchart TD\n    n_architect[Architect]");
}
