namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the run canvas (issue #10 / ADR 0025): one graph per view —
/// HTML node cards carry status, roles and run output, edges render as SVG
/// on a shared layout, the camera follows the active node, and the canvas
/// degrades gracefully without JavaScript.
/// </summary>
public sealed class RunGraphComponentTests
{
    [Fact]
    public void Render_WithoutJavaScript_RendersNodesAndEdges()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        // Strict mode: unhandled JS interop would fail the test — the
        // canvas must survive without any JavaScript.
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".flow-node").Count.ShouldBe(2);
        cut.FindAll("svg .flow-edge").Count.ShouldBe(1);
        cut.FindAll(".node-card").Count.ShouldBe(0);
    }

    [Fact]
    public void Render_ShowsStatusesAndRolesInsideTheNodes()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.Find(".flow-node").TextContent.ShouldContain("Architect");
        cut.Markup.ShouldContain("Architect");
        cut.Markup.ShouldContain("architect");
        cut.Find(".flow-node.state-completed").TextContent.ShouldContain("Completed");
    }

    [Fact]
    public void Render_FreeTextQuestionNode_IsMarkedInItsCard()
    {
        // ADR 0024: a node whose question expects a typed answer is marked.
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.Markup.ShouldContain("asks free text");
    }

    [Fact]
    public void Render_MarksActiveNodeWithIsActiveClassWhileRunIsLive()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        cut.FindAll(".flow-node.is-active").Count.ShouldBe(1);
        cut.Find(".flow-node.is-active").TextContent.ShouldContain("Implementer");
        cut.FindAll(".flow-live-run").Count.ShouldBe(1);
    }

    [Fact]
    public void Render_FoldsNodeRunsIntoTheNodes()
    {
        var graph = CreateGraph();
        var runs = new List<NodeRunDto>
        {
            new(Guid.NewGuid(), "implementer", "Implementer", "implementer", "Failed", 1,
                null, null, null, "timeout after 120s"),
        };
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.NodeRuns, runs));

        var node = cut.Find(".flow-node.state-failed");
        node.TextContent.ShouldContain("Implementer");
        node.TextContent.ShouldContain("iteration 2");
        node.TextContent.ShouldContain("timeout after 120s");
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
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll("svg .flow-edge-loop").Count.ShouldBe(1);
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
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll("svg .flow-edge-loop").Count.ShouldBe(1);
    }

    [Fact]
    public void Render_ForkNode_MarksItAsParallelAndDrawsSplitAndRejoinEdges()
    {
        // ADR 0018: the parallel fork is its own node — one edge into each
        // branch head (split) and one edge from each branch tail to the
        // join successor (rejoin).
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

        cut.FindAll(".flow-node.is-fork").Count.ShouldBe(1);
        cut.FindAll("svg .flow-edge").Count.ShouldBe(4);
    }

    [Fact]
    public void Render_QuestionNode_ShowsTheAsksChip()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".flow-node-question").Count.ShouldBe(1);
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