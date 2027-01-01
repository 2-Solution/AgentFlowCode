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
    public void Render_FreeTextQuestionNode_IsMarkedInItsCard()
    {
        // ADR 0024: a node whose question expects a typed answer is marked.
        var graph = CreateGraph();
        using var context = new BunitContext();

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.Markup.ShouldContain("asks free text");
        cut.Markup.ShouldNotContain("asks </");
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

    [Fact]
    public void Render_ForkNode_MarksItAsParallelAndDrawsSplitAndRejoinEdges()
    {
        // ADR 0018: the run graph shows the parallel fork as its own node —
        // one edge into each branch head (split) and one edge from each
        // branch tail to the join successor (rejoin).
        var graph = CreateGraph() with
        {
            Nodes =
            [
                new GraphNodeDto("review-fork", "Review fork", "parallel", "-", "stub", false, "Completed", IsParallel: true),
                new GraphNodeDto("code-review", "Code review", "reviewer", "code-review", "stub", false, "Completed"),
                new GraphNodeDto("security-review", "Security review", "reviewer", "security-review", "stub", false, "Completed"),
                new GraphNodeDto("consolidate", "Consolidate", "consolidator", "consolidate", "stub", false, "Pending"),
            ],
            Edges =
            [
                new GraphEdgeDto("review-fork", "code-review", null, false),
                new GraphEdgeDto("review-fork", "security-review", null, false),
                new GraphEdgeDto("code-review", "consolidate", null, false),
                new GraphEdgeDto("security-review", "consolidate", null, false),
            ],
        };
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll("svg .graph-node-fork").Count.ShouldBe(1);
        cut.Markup.ShouldContain("parallel fork");
        cut.FindAll("svg .graph-edge").Count.ShouldBe(4);
    }

    private static GraphDto CreateGraph() => new(
        WorkflowId: "sample-1",
        Title: "Architect -> Implementer",
        Description: "Test graph",
        TriggerKind: "OnTaskCreated",
        Nodes:
        [
            new GraphNodeDto("architect", "Architect", "architect", "architect", "stub", false, "Completed"),
            new GraphNodeDto("implementer", "Implementer", "implementer", "implementer", "stub", true, "Running",
                IsFreeTextQuestion: true),
        ],
        Edges: [new GraphEdgeDto("architect", "implementer", null, false)],
        Mermaid: "flowchart TD\n    n_architect[Architect]");
}
