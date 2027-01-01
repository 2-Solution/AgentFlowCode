namespace AgentFlowCode.Web.Tests;

using System.Globalization;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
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
        viewport.Wheel(new WheelEventArgs { DeltaY = 100 });
        var twoNotches = ReadCamera(cut);

        // One notch down zooms out by the wheel step; a second notch zooms
        // out farther (the step compounds).
        oneNotch.Scale.ShouldBeLessThan(before.Scale);
        oneNotch.Scale.ShouldBeGreaterThan(before.Scale * 0.8);
        twoNotches.Scale.ShouldBeLessThan(oneNotch.Scale);
        twoNotches.Scale.ShouldBeLessThan(before.Scale * 0.8);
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
    public void FitButton_WithViewportMeasurement_FramesTheWholeGraph()
    {
        // Issue #16: Fit must move the camera from whatever it is — including
        // when the browser measurement DID arrive (the deployed defect: the
        // measurement never came, so Fit/Follow were silent no-ops).
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        var viewport = cut.Find(".flow-viewport");
        InvokeViewport(cut, 1000, 500);
        var measured = ReadCamera(cut);
        measured.Scale.ShouldBeLessThan(1);

        // Zoom in past the fit, then Fit again: the camera returns to the fit.
        viewport.Wheel(new WheelEventArgs { DeltaY = -100 });
        ReadCamera(cut).Scale.ShouldBeGreaterThan(measured.Scale);

        cut.FindAll("button").Single(b => b.TextContent == "Fit").Click();
        ReadCamera(cut).ShouldBe(measured);
    }

    [Fact]
    public void FollowButton_WithViewportMeasurement_CentersTheActiveNode()
    {
        // Issue #16: Follow centers the active node even after the operator
        // zoomed/panned away (before: silent no-op without a measurement).
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "n2")
            .Add(p => p.RunState, "WaitingForUser"));

        InvokeViewport(cut, 1000, 500);
        var viewport = cut.Find(".flow-viewport");
        // The viewport report centers n2 (column center 610, row center 57)
        // in the fallback viewport width and the measured height:
        // 960/2 - 610 = -130, 500/2 - 57 = 193.
        var centered = ReadCamera(cut);
        centered.X.ShouldBe(-130, 0.5);
        centered.Y.ShouldBe(193, 0.5);
        // Three notches out at the viewport center (500, 250): the content
        // point under the center stays there. The rendered transform is
        // rounded to thousandths (TransformStyle).
        viewport.Wheel(new WheelEventArgs { DeltaY = 300 });
        var before = ReadCamera(cut);
        var contentX = (500 - centered.X) / centered.Scale;
        var contentY = (250 - centered.Y) / centered.Scale;
        (contentX * before.Scale + before.X).ShouldBe(500, 0.5);
        (contentY * before.Scale + before.Y).ShouldBe(250, 0.5);
        before.Scale.ShouldBe(Math.Pow(1 / CanvasPointerState.WheelStep, 3), 0.001);

        cut.FindAll("button").Single(b => b.TextContent == "Follow").Click();

        var camera = ReadCamera(cut);
        // Follow re-centers n2: -130, 193.
        camera.X.ShouldBe(-130, 0.5);
        camera.Y.ShouldBe(193, 0.5);
        camera.Scale.ShouldBe(1);
    }

    [Fact]
    public void FollowButton_WithoutMeasurement_StillCentersAtTheFallbackSize()
    {
        // Issue #13 fallback kept for Follow (it used to be a no-op): the
        // fallback viewport is 960 wide, node n3 (layout left 800) centers at -410.
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "n3")
            .Add(p => p.RunState, "Running"));

        cut.FindAll("button").Single(b => b.TextContent == "Follow").Click();

        ReadCamera(cut).X.ShouldBe(-410, 0.5);
    }

    [Fact]
    public void WheelZoom_LineModeDelta_ZoomsLikeAPixelNotch()
    {
        // Issue #16: Chrome reports trackpad wheel deltas in LINES
        // (deltaY 3 per notch); the raw value must not make the zoom static.
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters.Add(p => p.Graph, graph));

        var viewport = cut.Find(".flow-viewport");
        // 150 lines × 3 px = 450 px → 4.5 notches out.
        viewport.Wheel(new WheelEventArgs { DeltaY = 150, DeltaMode = 1 });
        ReadCamera(cut).Scale.ShouldBe(Math.Pow(1 / CanvasPointerState.WheelStep, 4.5), 0.001);
    }

    [Fact]
    public void WheelZoom_FractionalDelta_StillZooms()
    {
        // Trackpads emit fractional deltas; a third of a notch must not round to nothing.
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters.Add(p => p.Graph, graph));

        cut.Find(".flow-viewport").Wheel(new WheelEventArgs { DeltaY = 30 });
        ReadCamera(cut).Scale.ShouldBeLessThan(1);
    }

    [Fact]
    public void JsWheel_WithMeasuredViewport_AnchorsAtTheReportedCursor()
    {
        // The JS listener reports the real cursor position (clientX/Y) and
        // the delta mode; the anchor must hold for that content point.
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "n1")
            .Add(p => p.RunState, "Running"));

        InvokeViewport(cut, 1000, 500);
        // The viewport report centers the active node (n1), so that is the
        // "before" camera; one notch in at (300, 200) anchors that content point.
        var before = ReadCamera(cut);
        InvokeCanvasWheel(cut, 0, -100, 0, 300, 200, false);
        var after = ReadCamera(cut);

        after.Scale.ShouldBeGreaterThan(before.Scale);
        var contentX = (300 - before.X) / before.Scale;
        var contentY = (200 - before.Y) / before.Scale;
        (contentX * after.Scale + after.X).ShouldBe(300, 0.5);
        (contentY * after.Scale + after.Y).ShouldBe(200, 0.5);
    }

    [Fact]
    public void JsWheel_TwiceBeforeRender_StillAnchorsOnTheCursor()
    {
        // Issue #16: two wheel events in one frame must compound on the
        // CURRENT camera — an anchor derived from the rendered (stale)
        // camera would drift away from the cursor.
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters.Add(p => p.Graph, graph));

        var start = ReadCamera(cut);
        InvokeCanvasWheel(cut, 0, -100, 0, 400, 300, false);
        InvokeCanvasWheel(cut, 0, -100, 0, 400, 300, false);
        var after = ReadCamera(cut);

        // Two notches in compound on the current camera.
        after.Scale.ShouldBe(Math.Pow(CanvasPointerState.WheelStep, 2), 0.001);
        // The content point under (400, 300) after the FIRST zoom stays there.
        var midScale = start.Scale * CanvasPointerState.WheelStep;
        var midX = 400 - (400 - start.X) / start.Scale * midScale;
        var midY = 300 - (300 - start.Y) / start.Scale * midScale;
        var contentX = (400 - midX) / midScale;
        var contentY = (300 - midY) / midScale;
        (contentX * after.Scale + after.X).ShouldBe(400, 0.5);
        (contentY * after.Scale + after.Y).ShouldBe(300, 0.5);
    }

    [Fact]
    public void Fit_FollowAndZoom_KeyboardPaths_MoveTheCamera()
    {
        // Issue #16: the keyboard shortcuts share the Fit/Follow code paths.
        var graph = CreateWideGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "n3")
            .Add(p => p.RunState, "Running"));

        var viewport = cut.Find(".flow-viewport");
        viewport.KeyDown("0");
        ReadCamera(cut).Scale.ShouldBeLessThan(1);

        viewport.KeyDown("a");
        ReadCamera(cut).X.ShouldBe(-410, 0.5);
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

    /// <summary>Simulates the flowcanvas.js viewport report (ResizeObserver/rAF).</summary>
    private static void InvokeViewport(Bunit.IRenderedComponent<RunGraph> cut, double width, double height)
        => cut.InvokeAsync(() => cut.Instance.OnViewport(width, height));

    /// <summary>Simulates a wheel event reported by flowcanvas.js.</summary>
    private static void InvokeCanvasWheel(Bunit.IRenderedComponent<RunGraph> cut, double deltaX, double deltaY, int deltaMode, double clientX, double clientY, bool ctrlKey)
        => cut.InvokeAsync(() => cut.Instance.OnCanvasWheel(deltaX, deltaY, deltaMode, clientX, clientY, ctrlKey));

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
