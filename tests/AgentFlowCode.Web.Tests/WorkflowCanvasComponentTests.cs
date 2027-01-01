namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Shouldly;
using Xunit;

/// <summary>
/// Smoke tests for the workflow canvas: nodes render as cards, connecting
/// two nodes edits the shared structured spec, self-loops are rejected and
/// loop edges can be removed.
/// </summary>
public sealed class WorkflowCanvasComponentTests
{
    [Fact]
    public void Render_ShowsNodeCardsAndSequentialEdges()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node").Count.ShouldBe(2);
        cut.FindAll(".canvas-edge").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Markup.ShouldContain("architect");
        cut.Markup.ShouldContain("implementer");
    }

    [Fact]
    public void Connect_BackEdgeWithoutQuestion_IsRejectedInTheUi()
    {
        var spec = Spec();
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        // "connect" from the second node back to the first without a question
        // is rejected; forward connection reorders instead. Use the second
        // node's port on the first node: back edge without question fails.
        cut.FindAll(".canvas-port")[1].Click();
        cut.FindAll(".canvas-node")[0].Click();

        cut.Markup.ShouldContain("question");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer"]);
    }

    [Fact]
    public void Connect_ForwardSkip_ReordersTargetBehindSource()
    {
        var spec = Spec();
        spec.Nodes = [.. spec.Nodes, new WorkflowNodeSpec("third", "third", "third", "implementer", "stub", null, null)];
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-port")[0].Click();
        cut.FindAll(".canvas-node")[2].Click();

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "third", "implementer"]);
        cut.Markup.ShouldContain("now follows");
    }

    [Fact]
    public void AddNode_AppendsNodeToTheSpec()
    {
        var spec = Spec();
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.Find(".canvas-toolbar button").Click();

        spec.Nodes.Count.ShouldBe(3);
        spec.Nodes[2].Id.ShouldBe("node-3");
    }

    [Fact]
    public void RemoveNode_RemovesCardAndSpecEntry()
    {
        var spec = Spec();
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node-remove")[0].Click();

        spec.Nodes.Select(n => n.Id).ShouldBe(["implementer"]);
        cut.FindAll(".canvas-node").Count.ShouldBe(1);
    }

    [Fact]
    public void ClearLoop_OnLoopEdgeClick_ClearsTheQuestionLoop()
    {
        var spec = Spec();
        spec.Nodes =
        [
            spec.Nodes[0],
            spec.Nodes[1] with
            {
                Question = new QuestionNodeSpec("ok?", ["retry", "done"], "done", "ask", "retry", "architect", 2),
            },
        ];
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.Find(".canvas-edge-loop").Click();

        spec.Nodes.Single(n => n.Id == "implementer").Question!.LoopTarget.ShouldBeNull();
        cut.FindAll(".canvas-edge-loop").Count.ShouldBe(0);
    }

    [Fact]
    public void Render_ParallelSpec_MarksForkNodeAndDrawsSplitAndRejoinEdges()
    {
        // ADR 0018: the canvas renders the parallel fork as a card (with the
        // branch count) plus one edge into each branch head and one edge
        // from each branch tail to the join successor.
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, ParallelSpec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node-fork").Count.ShouldBe(1);
        cut.Markup.ShouldContain("parallel fork - 2 branches");
        var fork = cut.FindAll(".canvas-node").Single(n => n.TextContent.Contains("Review fork"));
        fork.ClassList.ShouldContain("canvas-node-fork");
        // 1 edge into each of the 2 branch heads + 1 edge from each branch tail.
        cut.FindAll(".canvas-edge").Count.ShouldBe(4);
    }

    private static WorkflowSpec ParallelSpec() => new(
        "demo",
        "Demo",
        string.Empty,
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec(
                "review-fork", "Review fork", "parallel", "parallel", "stub", null, null)
            {
                Branches =
                [
                    [new WorkflowNodeSpec("code-review", "Code review", "code-review", "reviewer", "stub", null, null)],
                    [new WorkflowNodeSpec("security-review", "Security review", "security-review", "reviewer", "stub", null, null)],
                ],
            },
            new WorkflowNodeSpec("consolidate", "Consolidate", "consolidate", "consolidator", "stub", null, null),
        ]);

    private static WorkflowSpec Spec() => new(
        "demo",
        "Demo",
        string.Empty,
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec("architect", "Architect", "architect", "architect", "stub", null, null),
            new WorkflowNodeSpec("implementer", "Implementer", "implementer", "implementer", "stub", null, null),
        ]);
}

/// <summary>
/// Regression tests for issue #13 on the editor canvas: node cards drag
/// individually (offset per node, Reset layout restores the shared layout),
/// wheel zoom follows the scroll delta anchored at the cursor, and the
/// Fit button works without a viewport measurement.
/// </summary>
public sealed class WorkflowCanvasInteractionTests
{
    [Fact]
    public void NodeDrag_MovesThatNodeOnly_AndDoesNotPan()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        var nodes = cut.FindAll(".canvas-node");
        var firstBefore = nodes[0].GetAttribute("style");
        var secondBefore = nodes[1].GetAttribute("style");
        var contentBefore = cut.Find(".canvas-content").GetAttribute("style");

        var first = cut.Find(".canvas-node");
        first.MouseDown(new MouseEventArgs { Button = 0, ClientX = 100, ClientY = 100 });
        first.MouseMove(new MouseEventArgs { ClientX = 140, ClientY = 130 });
        first.MouseUp(new MouseEventArgs());

        var firstAfter = cut.Find(".canvas-node").GetAttribute("style");
        var secondAfter = cut.FindAll(".canvas-node")[1].GetAttribute("style");
        var contentAfter = cut.Find(".canvas-content").GetAttribute("style");

        firstAfter.ShouldContain("left:60px");
        firstAfter.ShouldContain("top:50px");
        secondAfter.ShouldBe(secondBefore);
        contentAfter.ShouldBe(contentBefore);
    }

    [Fact]
    public void NodeDrag_DoesNotTriggerNodeSelection()
    {
        // Moving a node must not also select it (the click after a drag is
        // suppressed) — the spec and the selection stay untouched.
        using var context = new BunitContext();
        var selected = new List<string>();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, id => selected.Add(id)));

        var node = cut.FindAll(".canvas-node")[1];
        node.MouseDown(new MouseEventArgs { Button = 0, ClientX = 100, ClientY = 100 });
        node.MouseMove(new MouseEventArgs { ClientX = 160, ClientY = 140 });
        node.MouseUp(new MouseEventArgs());

        // Re-find after the re-renders: the click after the drag must be
        // suppressed (the handler id changes across renders).
        cut.FindAll(".canvas-node")[1].Click();

        selected.ShouldBeEmpty();
        cut.FindAll(".canvas-node.is-selected").Count.ShouldBe(0);
    }

    [Fact]
    public void ResetLayoutButton_ReturnsNodesToTheSharedLayout()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        var node = cut.Find(".canvas-node");
        node.MouseDown(new MouseEventArgs { Button = 0, ClientX = 100, ClientY = 100 });
        node.MouseMove(new MouseEventArgs { ClientX = 160, ClientY = 140 });
        node.MouseUp(new MouseEventArgs());

        cut.FindAll("button").Single(b => b.TextContent == "Reset layout").Click();

        cut.Find(".canvas-node").GetAttribute("style").ShouldBe("left:20px; top:20px;");
        cut.FindAll("button").ShouldNotContain(b => b.TextContent == "Reset layout");
    }

    [Fact]
    public void FitButton_WithoutViewportMeasurement_FitsTheGraph()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, WideSpec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.Find(".canvas-content").GetAttribute("style").ShouldBe("transform: translate(0px, 0px) scale(1);");

        cut.FindAll("button").Single(b => b.TextContent == "Fit").Click();

        var style = cut.Find(".canvas-content").GetAttribute("style") ?? string.Empty;
        style.ShouldNotBe("transform: translate(0px, 0px) scale(1);");
        style.ShouldContain("scale(0.");
    }

    [Fact]
    public void WheelZoom_ScrollDeltaDrivesTheStep()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        var surface = cut.Find(".canvas-surface");
        var before = ReadScale(cut);
        surface.Wheel(new WheelEventArgs { DeltaY = 100 });
        var oneNotch = ReadScale(cut);
        surface.Wheel(new WheelEventArgs { DeltaY = 100 });
        var twoNotches = ReadScale(cut);

        oneNotch.ShouldBeLessThan(before);
        twoNotches.ShouldBeLessThan(oneNotch);
    }

    // ------------------------------------------------------------ issue #16

    [Fact]
    public void JsWheel_LineModeDelta_ZoomsLikeAPixelNotch()
    {
        // Issue #16: trackpad wheel deltas arrive in lines (Chrome) — the
        // editor canvas must zoom like a pixel notch, not almost nothing.
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        var before = ReadScale(cut);
        // 150 lines × 3 px = 450 px → 4.5 notches out.
        cut.Find(".canvas-surface").Wheel(new WheelEventArgs { DeltaY = 150, DeltaMode = 1 });
        var after = ReadScale(cut);

        after.ShouldBeLessThan(before);
        Math.Abs(after - Math.Pow(1 / CanvasPointerState.WheelStep, 4.5)).ShouldBeLessThan(0.001);
    }

    [Fact]
    public void JsWheel_AnchorsAtTheReportedCursor()
    {
        // The JS listener reports the cursor position (clientX/Y) with the
        // delta; the content point under the cursor stays under it.
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        // One notch IN at the reported cursor (negative deltaY).
        cut.InvokeAsync(() => cut.Instance.OnCanvasWheel(0, -100, 0, 250, 120, false));
        var style = cut.Find(".canvas-content").GetAttribute("style") ?? string.Empty;
        // Identity camera, anchor (250, 120): new X = 250 - 250*1.2, Y likewise.
        style.ShouldContain("scale(1.2)");
        style.ShouldContain("translate(-50px, -24px)");
    }

    [Fact]
    public void FitButton_AnimatesTheCameraToTheFit()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, WideSpec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll("button").Single(b => b.TextContent == "Fit").Click();

        cut.Find(".canvas-content").ClassList.ShouldContain("is-animating");
    }

    private static double ReadScale(Bunit.IRenderedComponent<WorkflowCanvas> cut)
    {
        var style = cut.Find(".canvas-content").GetAttribute("style") ?? string.Empty;
        var match = System.Text.RegularExpressions.Regex.Match(style, @"scale\((-?[\d.]+)\)");
        return double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static WorkflowSpec WideSpec() => new(
        "demo",
        "Demo",
        string.Empty,
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec("n1", "One", "role", "agent", "stub", null, null),
            new WorkflowNodeSpec("n2", "Two", "role", "agent", "stub", null, null),
            new WorkflowNodeSpec("n3", "Three", "role", "agent", "stub", null, null),
            new WorkflowNodeSpec("n4", "Four", "role", "agent", "stub", null, null),
            new WorkflowNodeSpec("n5", "Five", "role", "agent", "stub", null, null),
        ]);

    private static WorkflowSpec Spec() => new(
        "demo",
        "Demo",
        string.Empty,
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec("architect", "Architect", "architect", "architect", "stub", null, null),
            new WorkflowNodeSpec("implementer", "Implementer", "implementer", "implementer", "stub", null, null),
        ]);
}
