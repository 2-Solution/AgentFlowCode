namespace AgentFlowCode.Web.Tests;

using System.Globalization;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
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
/// <summary>
/// Regression tests for issue #13 on the run canvas: node cards are
/// draggable (offset per node, no viewport pan), wheel zoom is anchored at
/// the cursor and driven by the scroll delta, Fit/Follow work even without a
/// viewport measurement, and the active element carries the animation classes
/// while the run is live.
/// </summary>
public sealed class RunGraphInteractionTests
{
    [Fact]
    public void NodeDrag_MovesThatNodeOnly_AndDoesNotPan()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var nodes = cut.FindAll(".flow-node");
        var firstBefore = nodes[0].GetAttribute("style");
        var secondBefore = nodes[1].GetAttribute("style");
        var contentBefore = cut.Find(".flow-content").GetAttribute("style");

        // Press on the first card, drag it, release.
        var first = cut.Find(".flow-node");
        first.MouseDown(new MouseEventArgs { Button = 0, ClientX = 100, ClientY = 100 });
        first.MouseMove(new MouseEventArgs { ClientX = 140, ClientY = 130 });
        first.MouseUp(new MouseEventArgs());

        var firstAfter = cut.Find(".flow-node").GetAttribute("style");
        var secondAfter = cut.FindAll(".flow-node")[1].GetAttribute("style");
        var contentAfter = cut.Find(".flow-content").GetAttribute("style");

        // The dragged card moved by the drag delta (40, 30) ...
        firstAfter.ShouldContain("left:60px");
        firstAfter.ShouldContain("top:50px");
        // ... the other card and the camera (viewport pan) did not move.
        secondAfter.ShouldBe(secondBefore);
        contentAfter.ShouldBe(contentBefore);
    }

    [Fact]
    public void NodeDrag_ResetLayoutButton_ReturnsTheNodeToItsLayoutPosition()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var node = cut.Find(".flow-node");
        node.MouseDown(new MouseEventArgs { Button = 0, ClientX = 100, ClientY = 100 });
        node.MouseMove(new MouseEventArgs { ClientX = 160, ClientY = 140 });
        node.MouseUp(new MouseEventArgs());

        var reset = cut.FindAll("button").Single(b => b.TextContent == "Reset layout");
        reset.Click();

        cut.Find(".flow-node").GetAttribute("style").ShouldBe("left:20px; top:20px; width:180px;");
        cut.FindAll("button").ShouldNotContain(b => b.TextContent == "Reset layout");
    }

    [Fact]
    public void BackgroundPan_MovesTheCameraButNotTheNodes()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var nodeBefore = cut.Find(".flow-node").GetAttribute("style");
        var contentBefore = cut.Find(".flow-content").GetAttribute("style");

        var viewport = cut.Find(".flow-viewport");
        viewport.MouseDown(new MouseEventArgs { Button = 0, ClientX = 300, ClientY = 200 });
        // First move anchors, second move carries the pan delta.
        viewport.MouseMove(new MouseEventArgs { ClientX = 300, ClientY = 200 });
        viewport.MouseMove(new MouseEventArgs { ClientX = 350, ClientY = 240 });
        viewport.MouseUp(new MouseEventArgs());

        cut.Find(".flow-node").GetAttribute("style").ShouldBe(nodeBefore);
        cut.Find(".flow-content").GetAttribute("style").ShouldNotBe(contentBefore);
    }

    [Fact]
    public void WheelZoom_KeepsTheCursorPointAnchored()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var viewport = cut.Find(".flow-viewport");

        // Measure the cursor at (200, 150): one move sets the anchor, the
        // second move carries zero delta (no pan) so the anchor is exact.
        viewport.MouseMove(new MouseEventArgs { ClientX = 200, ClientY = 150 });
        viewport.MouseMove(new MouseEventArgs { ClientX = 200, ClientY = 150 });
        var before = ReadCamera(cut);

        // Scroll down (positive deltaY) zooms out one notch — the common
        // gesture direction; the anchor must hold either way.
        viewport.Wheel(new WheelEventArgs { DeltaY = 100 });
        var after = ReadCamera(cut);

        after.Scale.ShouldBeLessThan(before.Scale);
        after.Scale.ShouldBeGreaterThanOrEqualTo(before.Scale * 0.8);

        // The content point under the cursor stays under the cursor.
        var contentX = (200 - before.X) / before.Scale;
        var contentY = (150 - before.Y) / before.Scale;
        var mappedX = contentX * after.Scale + after.X;
        var mappedY = contentY * after.Scale + after.Y;
        mappedX.ShouldBe(200, 0.5);
        mappedY.ShouldBe(150, 0.5);
    }

    [Fact]
    public void WheelZoom_ScrollDeltaDrivesTheStep()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var viewport = cut.Find(".flow-viewport");
        var before = ReadCamera(cut);
        viewport.Wheel(new WheelEventArgs { DeltaY = 100 });
        var oneNotch = ReadCamera(cut);
        viewport.Wheel(new WheelEventArgs { DeltaY = 200 });
        var threeNotches = ReadCamera(cut);

        // One notch down zooms out by the wheel step; three notches zoom out
        // farther (the step compounds with the delta).
        oneNotch.Scale.ShouldBeLessThan(before.Scale);
        oneNotch.Scale.ShouldBeGreaterThan(before.Scale * 0.8);
        threeNotches.Scale.ShouldBeLessThan(oneNotch.Scale);
        threeNotches.Scale.ShouldBeLessThan(before.Scale * 0.8);
    }

    [Fact]
    public void FitButton_WithoutViewportMeasurement_StillFitsTheGraph()
    {
        // Issue #13: Fit/Follow did nothing when the viewport measurement
        // never arrived (no JS / strict interop): they must frame the graph
        // at the fallback viewport size instead.
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.Find(".flow-content").GetAttribute("style").ShouldBe("transform: translate(0px, 0px) scale(1);");

        cut.FindAll("button").Single(b => b.TextContent == "Fit").Click();

        var camera = ReadCamera(cut);
        camera.Scale.ShouldBeLessThan(1);
        camera.Scale.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void FollowButton_WithoutViewportMeasurement_CentersTheActiveNode()
    {
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "n3")
            .Add(p => p.RunState, "Running"));

        cut.FindAll("button").Single(b => b.TextContent == "Follow").Click();

        var camera = ReadCamera(cut);
        // The active node (fourth column, layout left 800) is centered:
        // viewport fallback 960/2 - (800 + 90) = -410.
        camera.X.ShouldBe(-410, 0.5);
        camera.Scale.ShouldBe(1);
    }

    [Fact]
    public void ActiveNode_CarriesTheAnimationClassesWhileRunIsLive()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var active = cut.Find(".flow-node.is-active");
        active.TextContent.ShouldContain("Implementer");
        // The running node carries the running marker and the live canvas the
        // sweep container; the active card additionally gets the pulse class.
        active.ClassList.ShouldContain("state-running");
        active.ClassList.ShouldContain("is-running");
        cut.FindAll(".flow-live-run").Count.ShouldBe(1);
    }

    [Fact]
    public void ActiveNode_WithoutLiveRun_DoesNotCarryTheLiveClasses()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Completed"));

        cut.FindAll(".flow-live-run").Count.ShouldBe(0);
        cut.FindAll(".flow-node.is-running").Count.ShouldBe(0);
    }

    private static (double Scale, double X, double Y) ReadCamera(Bunit.IRenderedComponent<RunGraph> cut)
    {
        var style = cut.Find(".flow-content").GetAttribute("style") ?? string.Empty;
        var translate = System.Text.RegularExpressions.Regex.Match(style, @"translate\((-?[\d.]+)px, (-?[\d.]+)px\)");
        var scale = System.Text.RegularExpressions.Regex.Match(style, @"scale\((-?[\d.]+)\)");
        return (
            double.Parse(scale.Groups[1].Value, CultureInfo.InvariantCulture),
            double.Parse(translate.Groups[1].Value, CultureInfo.InvariantCulture),
            double.Parse(translate.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    private static GraphDto CreateWideGraph()
    {
        var nodes = new List<GraphNodeDto>();
        var edges = new List<GraphEdgeDto>();
        for (var i = 0; i < 4; i++)
        {
            nodes.Add(new GraphNodeDto($"n{i}", $"Node {i}", "role", "agent", "stub", false, i == 3 ? "Running" : "Completed"));
            if (i > 0)
            {
                edges.Add(new GraphEdgeDto($"n{i - 1}", $"n{i}", null, false));
            }
        }

        return new GraphDto("w", "t", "d", "k", nodes, edges, "m");
    }

    private static GraphDto CreateGraph() => new(
        WorkflowId: "sample-1",
        Title: "Architect -> Implementer",
        Description: "Test graph",
        TriggerKind: "OnTaskCreated",
        Nodes:
        [
            new GraphNodeDto("architect", "Architect", "architect", "architect", "stub", false, "Completed"),
            new GraphNodeDto("implementer", "Implementer", "implementer", "implementer", "stub", false, "Running"),
        ],
        Edges: [new GraphEdgeDto("architect", "implementer", null, false)],
        Mermaid: "flowchart TD");
}
