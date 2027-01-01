namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services.Graph;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Stubs the library's viewport measurement (getBoundingClientRect +
/// ObserveResizes, called once per render by DiagramCanvas); keeps strict
/// mode so any other JS call fails the test.
/// </summary>
internal static class CanvasTestInterop
{
    internal static void StubViewportMeasurement(BunitContext context)
    {
        context.JSInterop.Setup<Blazor.Diagrams.Core.Geometry.Rectangle>("ZBlazorDiagrams.getBoundingClientRect", _ => true)
            .SetResult(new Blazor.Diagrams.Core.Geometry.Rectangle(0, 0, 960, 540));
        context.JSInterop.SetupVoid("ZBlazorDiagrams.observe", _ => true).SetVoidResult();
        context.JSInterop.SetupVoid("ZBlazorDiagrams.unobserve", _ => true).SetVoidResult();
    }
}

/// <summary>
/// Tests for the run canvas (issue #10 / ADR 0025 visuals, ADR 0027 library
/// layer): one graph per view — HTML node cards carry status, roles and run
/// output, edges render as the library's SVG links on the shared layout, and
/// the camera follows the active node. The library's pointer pipeline (pan,
/// wheel zoom, node drag) cannot be dispatched under bUnit — it runs through
/// the browser's pointer events — so the interaction math is covered by the
/// pure CanvasCamera/WorkflowPathGenerator tests (issue #14) instead.
/// </summary>
public sealed class RunGraphComponentTests
{
    [Fact]
    public void Render_WithoutJavaScript_RendersNodesAndEdges()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        // Strict mode: unhandled JS interop would fail the test — the
        // canvas must survive without any JavaScript. The library measures
        // its viewport through JS (getBoundingClientRect); that one call is
        // stubbed, everything else must stay unhandled (Fit/Follow then fall
        // back to the fallback viewport).
        CanvasTestInterop.StubViewportMeasurement(context);

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".diagram-node").Count.ShouldBe(2);
        cut.FindAll(".flow-node").Count.ShouldBe(2);
        cut.FindAll("g.diagram-link").Count.ShouldBe(1);
        cut.FindAll(".node-card").Count.ShouldBe(0);
    }

    [Fact]
    public void Render_ShowsStatusesAndRolesInsideTheNodes()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);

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
        CanvasTestInterop.StubViewportMeasurement(context);

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.Markup.ShouldContain("asks free text");
    }

    [Fact]
    public void Render_MarksActiveNodeWithIsActiveClassWhileRunIsLive()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);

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
        CanvasTestInterop.StubViewportMeasurement(context);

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
        CanvasTestInterop.StubViewportMeasurement(context);

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".flow-link-loop").Count.ShouldBe(1);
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
        CanvasTestInterop.StubViewportMeasurement(context);

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".flow-link-loop").Count.ShouldBe(1);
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
        CanvasTestInterop.StubViewportMeasurement(context);

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".flow-node.is-fork").Count.ShouldBe(1);
        cut.FindAll("g.diagram-link").Count.ShouldBe(4);
    }

    [Fact]
    public void Render_QuestionNode_ShowsTheAsksChip()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);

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
/// Issue #13 regression coverage on the library layer (ADR 0027): the
/// active-element animation classes survive the migration, and Fit/Follow
/// work without a viewport measurement (the fallback camera). The pointer
/// pipeline (node drag, background pan, cursor-anchored wheel zoom) runs
/// through the browser's pointer events and cannot be dispatched under
/// bUnit — its math lives in the pure CanvasCamera functions, covered by
/// CanvasCameraTests, and the library's own behaviors are exercised by the
/// app (issue #14 documents the gap).
/// </summary>
public sealed class RunGraphInteractionTests
{
    [Fact]
    public void ActiveNode_CarriesTheAnimationClassesWhileRunIsLive()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Running"));

        var active = cut.Find(".flow-node.is-active");
        active.TextContent.ShouldContain("Implementer");
        // The running node carries the running marker and the live canvas
        // the sweep container; the active card additionally gets the pulse.
        active.ClassList.ShouldContain("state-running");
        active.ClassList.ShouldContain("is-running");
        cut.FindAll(".flow-live-run").Count.ShouldBe(1);
    }

    [Fact]
    public void CanvasWheel_IsClaimed_AndTheHostAppliesTheDeltaStep()
    {
        // Issue #16 / ADR 0028: the claimed wheel event reaches the host
        // (JSInvokable OnCanvasWheel) and moves the camera — anchored at
        // the cursor, stepped by the normalized delta.
        var graph = CreateGraph();
        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        host.ViewportWidth.ShouldBe(960);
        host.ViewportHeight.ShouldBe(540);

        // One notch out at the cursor (viewport center): the camera steps
        // down by WheelStepPer100Px, anchored at the anchor.
        var (panX, panY) = host.Pan;
        host.Scale.ShouldBe(1);
        host.OnCanvasWheel(new WheelClaim(480, 270, 0, 100, 0, false)).GetAwaiter().GetResult();
        cut.WaitForAssertion(() => host.Scale.ShouldBe(1 / CanvasCamera.WheelStepPer100Px, 0.0001));
        host.Pan.X.ShouldNotBe(panX);
    }

    [Fact]
    public void ActiveNode_WithoutLiveRun_DoesNotCarryTheLiveClasses()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer")
            .Add(p => p.RunState, "Completed"));

        cut.FindAll(".flow-live-run").Count.ShouldBe(0);
        cut.FindAll(".flow-node.is-running").Count.ShouldBe(0);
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
