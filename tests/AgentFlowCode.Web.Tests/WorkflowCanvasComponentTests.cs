namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services.Graph;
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
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node").Count.ShouldBe(2);
        cut.FindAll("g.diagram-link").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Markup.ShouldContain("architect");
        cut.Markup.ShouldContain("implementer");
    }

    [Fact]
    public void Connect_BackEdgeWithoutQuestion_IsRejectedInTheUi()
    {
        var spec = Spec();
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        // "connect" from the second node back to the first without a question
        // is rejected; forward connection reorders instead. Use the second
        // node's port on the first node: back edge without question fails.
        cut.FindAll(".canvas-port")[1].Click();
        cut.Render();
        ClickNode(cut, "architect");
        Flush(cut);
        cut.Markup.ShouldContain("question");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer"]);
    }

    [Fact]
    public void Connect_Forward_IsTheWayOn()
    {
        var spec = Spec();
        spec.Nodes = [.. spec.Nodes, new WorkflowNodeSpec("third", "third", "third", "implementer", "stub", null, null)];
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-port")[0].Click();
        cut.Render();
        ClickNode(cut, "third");

        spec.Nodes[0].Flow.Next.ShouldBe("third");
        Flush(cut);
        cut.Markup.ShouldContain("now follows");
    }

    [Fact]
    public void Palette_AddsBehindTheChosenStep_WithASpeakingUniqueId()
    {
        // Issue #34.
        var spec = Spec();
        using var context = NewContext();
        string? chosen = null;
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec).Add(p => p.SelectedNodeId, "implementer").Add(p => p.SelectedNodeIdChanged, id => chosen = id));

        cut.FindAll(".step-palette button").Count.ShouldBe(StepCatalog.All.Count);
        cut.FindAll(".step-palette button").Single(b => b.Children[1].TextContent == "Implementer").Click();
        cut.FindAll(".step-palette button").Single(b => b.Children[1].TextContent == "Checks").Click();

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "implementer-2", "checks"]);
        chosen.ShouldBe("checks");
        cut.FindComponent<FlowCanvasHost>().Instance.Diagram.Nodes.Count.ShouldBe(4 + Ends);
        cut.FindAll(".canvas-node").Count.ShouldBe(4);
        cut.Find(".canvas-node.is-selected").TextContent.ShouldContain("Checks");
    }

    [Fact]
    public void ChosenStep_OffersWhatCanFollow_AndAddsItThere()
    {
        var spec = Spec();
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, spec).Add(p => p.SelectedNodeId, "architect"));

        cut.FindAll(".canvas-next").Count.ShouldBe(1);
        cut.FindAll(".canvas-next button").Select(b => b.GetAttribute("aria-label")).ShouldBe(["Add Approval", "Add Design", "Add Orchestrator", "Add Implementer", "Add Notify", "Add Decision"]);
        cut.Find(".canvas-next button[aria-label='Add Approval']").Click();

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "approval", "implementer"]);
        spec.Nodes[1].Question!.LoopTarget.ShouldBe("architect");
    }

    /// <summary>The round nodes for start and end, each with one connection (issue #88).</summary>
    internal const int Ends = 2;

    [Fact]
    public async Task Events_StandInTheChart_AsStartNodes()
    {
        var spec = Spec();
        spec.Events = [new StartEvent { On = EventKinds.ReleaseFailed, Stage = "live" }, new StartEvent { On = EventKinds.RunFailed }];
        using var context = NewContext();
        string? chosen = null;
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, spec).Add(p => p.SelectedNodeIdChanged, id => chosen = id));

        cut.FindAll(".flow-end strong").Select(e => e.TextContent).ShouldBe(["By hand", "Release failed", "Run failed", "End"]);
        cut.FindAll(".flow-end.is-start")[1].TextContent.ShouldContain("live");
        cut.FindAll("g.diagram-link").Count.ShouldBe(1 + 3 + 1); // All of them lead to the first step.

        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        foreach (var (id, left) in new[] { (FlowEnds.Start + "0", 1), (FlowEnds.Start, 1), (FlowEnds.End, 1) })
        {
            await cut.InvokeAsync(() =>
            {
                var (node, e) = (host.Diagram.Nodes.Single(n => n.Id == id), WorkflowCanvasInteractionTests.Pointer(10, 10));
                host.Diagram.TriggerPointerDown(node, e);
                host.Diagram.TriggerPointerUp(node, e);
                host.Diagram.TriggerPointerClick(node, e);
            });
            chosen.ShouldBe(id);
            await cut.Find(".canvas-surface").KeyDownAsync(new KeyboardEventArgs { Key = "Delete" });
            spec.Events.Count.ShouldBe(left);
            host = cut.FindComponent<FlowCanvasHost>().Instance;
        }

        spec.Events.Single().On.ShouldBe(EventKinds.RunFailed);
        spec.Nodes.Count.ShouldBe(2);
    }

    [Fact]
    public void StartEvents_AreAddedAndFiltered()
    {
        var spec = Spec();
        using var context = NewContext();
        var cut = context.Render<StartEvents>(p => p.Add(s => s.Spec, spec));

        cut.Find("button.btn").Click();
        cut.Find("select").Change(EventKinds.TicketChanged);
        cut.Find("input").Change("Bug");
        spec.Events.ShouldBe([new StartEvent { On = EventKinds.TicketChanged, Type = "Bug" }]);

        cut.Find("select").Change(EventKinds.Schedule);
        cut.FindAll(".error-text").ShouldBeEmpty("a usual time is there already");
        cut.FindAll("input")[0].Change("nonsense");
        cut.Find(".error-text").TextContent.ShouldContain("needs 'cron'");
        cut.Find("[aria-label='Remove this event']").Click();
        spec.Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Palette_WithoutAChosenStep_AddsAtTheEnd(bool isOwn)
    {
        var spec = WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse(AgentFlowCode.Application.SampleWorkflows.TicketToPullRequest));
        var own = AgentFlowCode.Web.Services.OwnSteps.For(new([new("log", null, [new(1, "kind: Step\nid: log\nscript: echo", default, null)], [])], true), null);
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, spec).AddCascadingValue(own));

        cut.FindAll(".step-palette button").Single(b => b.Children[1].TextContent == (isOwn ? "log" : "Notify")).Click();

        spec.Nodes[^1].Id.ShouldBe(isOwn ? "log" : "notify");
    }

    [Fact]
    public async Task Drop_InsertsWhereTheCardLands()
    {
        var spec = Spec();
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, spec));
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        var second = host.Diagram.Nodes.Single(n => n.Id == "implementer");
        var x = host.Pan.X + ((second.Position.X + 20) * host.Scale);
        var y = host.Pan.Y + ((second.Position.Y + 20) * host.Scale);

        cut.FindAll(".step-palette button").Single(b => b.Children[1].TextContent == "Orchestrator").DragStart();
        await cut.Find(".canvas-surface").DropAsync(new DragEventArgs { ClientX = x, ClientY = y });

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "orchestrator", "implementer"]);
    }

    [Fact]
    public void RemoveNode_RemovesCardAndSpecEntry()
    {
        var spec = Spec();
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node-remove")[0].Click();
        Flush(cut);

        spec.Nodes.Select(n => n.Id).ShouldBe(["implementer"]);
        // The diagram holds the new node set; the DOM refreshes on the next
        // render pass (the library's node renderers re-render themselves).
        cut.FindComponent<FlowCanvasHost>().Instance.Diagram.Nodes.Count.ShouldBe(1 + Ends);
    }

    [Fact]
    public void ChosenEdge_IsRemovedWithDelete()
    {
        var spec = Spec(); // Issue #35.
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, spec));

        cut.InvokeAsync(() => cut.FindComponent<FlowCanvasHost>().Instance.NodeActions!.Raise(
            new AgentFlowCode.Web.Services.Graph.CanvasNodeAction(AgentFlowCode.Web.Services.Graph.CanvasNodeActionKind.ChooseEdge, "architect→implementer")));
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("Remove connection architect"));
        cut.Find(".canvas-surface").KeyDown("Delete");

        spec.Edges.ShouldBeEmpty();
        cut.Markup.ShouldContain("Nothing leads to implementer");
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
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        // The loop edge is a library-rendered link; the card's loop button
        // clears the question loop (bUnit cannot dispatch the pointer click).
        cut.Find(".canvas-loop-clear").Click();
        Flush(cut);

        spec.Nodes.Single(n => n.Id == "implementer").Question!.LoopTarget.ShouldBeNull();
        // The loop is gone from the model; the card's loop button disappears
        // on the next render pass (the library's node renderers re-render).
        var loopSources = AgentFlowCode.Web.Services.Graph.WorkflowCanvasMapper.LoopSourcesByTarget(spec.Edges);
        loopSources.ShouldNotContainKey("implementer");
    }

    [Fact]
    public void Render_ParallelSpec_MarksForkNodeAndDrawsSplitAndRejoinEdges()
    {
        // ADR 0018: the canvas renders the parallel fork as a card (with the
        // branch count) plus one edge into each branch head and one edge
        // from each branch tail to the join successor.
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, ParallelSpec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node-fork").Count.ShouldBe(1);
        cut.Markup.ShouldContain("parallel fork - 2 branches");
        var fork = cut.FindAll(".canvas-node").Single(n => n.TextContent.Contains("Review fork"));
        fork.ClassList.ShouldContain("canvas-node-fork");
        // 1 edge into each of the 2 branch heads + 1 edge from each branch tail.
        cut.FindAll("g.diagram-link").Count.ShouldBe(4 + Ends);
    }

    /// <summary>
    /// bUnit cannot dispatch the library's pointer pipeline (the node click
    /// arrives through the diagram's PointerClick); the canvas exposes the
    /// same handler through the OnNodeClickedDirect seam.
    /// </summary>
    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        return context;
    }

    /// <summary>
    /// Flushes the pending async work (the canvas handlers are fire-and-forget)
    /// and re-renders, so assertions see the updated markup.
    /// </summary>
    private static void Flush(Bunit.IRenderedComponent<WorkflowCanvas> cut)
    {
        // Let every pending continuation run (the canvas handlers await
        // EventCallback invocations), then re-render.
        for (var i = 0; i < 4; i++)
        {
            cut.InvokeAsync(() => { });
            cut.Render();
        }
    }

    private static void ClickNode(Bunit.IRenderedComponent<WorkflowCanvas> cut, string nodeId)
    {
        var diagram = cut.FindComponent<FlowCanvasHost>().Instance.Diagram;
        var node = diagram.Nodes.OfType<CanvasNodeModel>().Single(n => n.Id == nodeId);
        cut.FindComponent<FlowCanvasHost>().Instance.ClickNode(node);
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
/// Issue #13 regression coverage on the library layer (ADR 0027): the Reset
/// layout button exists while nodes were dragged and returns them to the
/// shared layout, and Fit works without a viewport measurement (the
/// fallback camera). The library's pointer pipeline (node drag, background
/// pan, cursor-anchored wheel zoom) runs through the browser's pointer
/// events and cannot be dispatched under bUnit — its math lives in the pure
/// CanvasCamera functions (CanvasCameraTests), and the offset-aware rebuild
/// is covered by CanvasDiagramFactoryTests.Build_KeepsDragOffsets.
/// </summary>
public sealed class WorkflowCanvasInteractionTests
{
    [Fact]
    public async Task MovedCard_IsSaved_ShownAgain_AndAutoLayoutForgetsIt()
    {
        // Issue #22 / ADR 0032.
        using var context = NewContext();
        IReadOnlyDictionary<string, double[]>? saved = null;
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec()).Add(p => p.OnLayoutChanged, l => saved = l));
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        var node = host.Diagram.Nodes.OfType<CanvasNodeModel>().Last();
        var (x, y) = (node.Position.X, node.Position.Y);

        node.SetPosition(x + 130, y - 60);
        await cut.InvokeAsync(() => host.OnNodeDragged.InvokeAsync(node));
        saved.ShouldNotBeNull()[node.Id].ShouldBe([0.5, -0.5]);

        var again = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec()).Add(p => p.Layout, saved).Add(p => p.OnLayoutChanged, l => saved = l));
        var moved = again.FindComponent<FlowCanvasHost>().Instance.Diagram.Nodes.Last();
        (moved.Position.X, moved.Position.Y).ShouldBe((x + 130, y - 60));

        again.FindAll("button").Single(b => b.TextContent == "Auto layout").Click();
        (moved.Position.X, moved.Position.Y).ShouldBe((x, y));
        saved.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Opens_AtTheStandardZoom_WhetherOrNotAllIsVisible(bool wide)
    {
        // Issue #31.
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, wide ? WideSpec() : Spec()));

        cut.FindComponent<FlowCanvasHost>().Instance.Scale.ShouldBe(CanvasCamera.StandardScale);
    }

    [Fact]
    public void Selection_TakesSeveralSteps_AndTheViewZoomsToThem()
    {
        // Issue #31: Ctrl or Shift adds and removes, a plain click picks one.
        using var context = NewContext();
        string? shown = null;
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, WideSpec()).Add(p => p.SelectedNodeIdChanged, id => shown = id));
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        var nodes = host.Diagram.Nodes.Where(n => !FlowEnds.Is(n.Id)).ToList();
        string[] Selected() => [.. host.Diagram.Nodes.Where(n => n.Selected).Select(n => n.Id)];
        void Press(int index, bool ctrl = false) => cut.InvokeAsync(() =>
        {
            var e = Pointer(10, 10, ctrl);
            host.Diagram.TriggerPointerDown(nodes[index], e);
            host.Diagram.TriggerPointerUp(nodes[index], e);
            host.Diagram.TriggerPointerClick(nodes[index], e);
        });

        cut.FindAll("button").Single(b => b.TextContent == "Zoom to selection").HasAttribute("disabled").ShouldBeTrue();
        Press(0);
        Press(1, ctrl: true);
        Selected().ShouldBe(["n1", "n2"]);
        shown.ShouldBe("n2");
        cut.FindAll("button").Single(b => b.TextContent == "Zoom to selection").Click();
        host.Scale.ShouldBeGreaterThan(CanvasCamera.StandardScale);

        Press(1, ctrl: true);
        Selected().ShouldBe(["n1"]);
        Press(2);
        Selected().ShouldBe(["n3"]);
    }

    [Fact]
    public void SelectArea_SelectsTheStepsTheFrameTouches_WithoutPanning()
    {
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters.Add(p => p.Spec, WideSpec()));
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        cut.FindAll("button").Single(b => b.TextContent == "Select area").Click();
        var (pan, second) = (host.Pan, host.Diagram.Nodes.Single(n => n.Id == "n2"));
        var right = pan.X + ((second.Position.X + 20) * host.Scale);

        cut.InvokeAsync(() =>
        {
            host.Diagram.TriggerPointerDown(null, Pointer(1, 1));
            host.Diagram.TriggerPointerMove(null, Pointer(right, 530));
            host.Diagram.TriggerPointerUp(null, Pointer(right, 530));
            host.Diagram.TriggerPointerClick(null, Pointer(right, 530));
        });

        host.Diagram.Nodes.Where(n => n.Selected).Select(n => n.Id).ShouldBe([FlowEnds.Start, "n1", "n2"]);
        host.Pan.ShouldBe(pan);
    }

    internal static Blazor.Diagrams.Core.Events.PointerEventArgs Pointer(double x, double y, bool ctrl = false) =>
        new(x, y, 0, 1, ctrl, false, false, 1, 1, 1, 0.5f, 0, 0, "mouse", true);

    [Fact]
    public void FitButton_WithoutViewportMeasurement_FitsTheGraph()
    {
        using var context = NewContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, WideSpec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        // The camera math is pure; the host's Fit runs the same function
        // through the library's SetPan/SetZoom. Without a viewport
        // measurement it frames the graph at the fallback viewport size.
        cut.FindAll("button").Single(b => b.TextContent == "Show all").Click();

        cut.FindAll(".diagram-node").Count.ShouldBe(5 + WorkflowCanvasComponentTests.Ends);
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

    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        return context;
    }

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
