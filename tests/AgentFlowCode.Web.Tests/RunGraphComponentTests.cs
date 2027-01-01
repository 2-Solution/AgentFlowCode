namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services.Graph;
using AgentFlowCode.Web.Services.RunView;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Stubs the library's viewport measurement (getBoundingClientRect +
/// ObserveResizes, called once per render by DiagramCanvas). Strict mode
/// stays on; the canvases treat other failing JS calls as "no JavaScript".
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
/// Tests for the run canvas (ADR 0027 library layer, ADR 0030 look): cards
/// with state, edges, handoffs, the camera and the decisions on a card. The
/// library's pointer pipeline cannot be dispatched under bUnit; the camera
/// math has its own tests.
/// </summary>
public sealed class RunGraphComponentTests : IDisposable
{
    private readonly BunitContext context = new();

    public RunGraphComponentTests() => CanvasTestInterop.StubViewportMeasurement(this.context);

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void Render_ShowsACardPerStepAndTheEdges()
    {
        var cut = this.Render(Graph("Completed", "Running"), "Running");

        cut.FindAll(".wf-node").Count.ShouldBe(2);
        cut.FindAll("g.diagram-link").Count.ShouldBe(1);
        cut.Find("[data-node=architect]").ClassList.ShouldContain("COMPLETED");
        var live = cut.Find("[data-node=implementer]");
        live.ClassList.ShouldContain("RUNNING");
        live.TextContent.ShouldContain("Implementer");
        live.TextContent.ShouldContain("Stub agent");
        cut.FindAll(".flow-live-run").Count.ShouldBe(1);
    }

    [Fact]
    public void Update_WithNewStates_ChangesTheCardsOfTheSameDiagram()
    {
        // Issue #17 regression: every event replaced the diagram while the
        // canvas stayed subscribed to the first one, so the picture froze
        // until the page was reloaded.
        var cut = this.Render(Graph("Running", "Pending"), "Running");
        var diagram = cut.FindComponent<FlowCanvasHost>().Instance.Diagram;

        cut.Render(p => p.Add(x => x.Graph, Graph("Completed", "Running")));

        cut.FindComponent<FlowCanvasHost>().Instance.Diagram.ShouldBeSameAs(diagram);
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-node=architect]").ClassList.ShouldContain("COMPLETED");
            cut.Find("[data-node=implementer]").ClassList.ShouldContain("RUNNING");
            cut.FindAll(".wf-edge-flow").Count.ShouldBe(1);
        });
        diagram.Links.OfType<RunLinkModel>().Single().Baton.ShouldNotBeNull().Text.ShouldBe("requirements");
    }

    [Fact]
    public void Update_WithOtherSteps_ShowsTheNewGraph()
    {
        var cut = this.Render(Graph("Running", "Pending"), "Running");
        var other = Graph("Running", "Pending");

        cut.Render(p => p.Add(x => x.Graph, other with { Nodes = [.. other.Nodes, Node("tester", "Pending")] }));

        cut.WaitForAssertion(() => cut.FindAll(".wf-node").Count.ShouldBe(3));
    }

    [Fact]
    public void Camera_FollowsTheLiveStep_ButHoldsAViewTheUserChose()
    {
        var cut = this.Render(Graph("Running", "Pending"), "Running");
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        host.Scale.ShouldBe(1);

        host.ZoomOut();
        var chosen = (host.Pan, host.Scale);
        cut.Render(p => p.Add(x => x.SelectedNodeId, "architect"));
        (host.Pan, host.Scale).ShouldBe(chosen);

        cut.Render(p => p.Add(x => x.Graph, Graph("Completed", "Running")));
        host.Scale.ShouldBe(1);
    }

    [Fact]
    public async Task ZoomButtonsAndKeys_Glide_ButTheWheelIsImmediate()
    {
        // Issue #20: plus and minus glide to the next scale in every canvas.
        var cut = this.Render(Graph("Completed", "Running"), "Running");
        var host = cut.FindComponent<FlowCanvasHost>().Instance;

        cut.Find(".flow-viewport").KeyDown("+");
        cut.Find(".flow-viewport").KeyDown("+");

        host.Scale.ShouldBe(CanvasCamera.WheelStep * CanvasCamera.WheelStep, 0.0001);
        cut.Find(".flow-viewport").ClassList.ShouldContain("is-framing");

        await cut.InvokeAsync(() => host.OnCanvasWheel(new WheelClaim(480, 270, 0, 3, 0, true)));
        cut.Find(".flow-viewport").ClassList.ShouldNotContain("is-framing");
    }

    [Fact]
    public async Task CanvasWheel_ZoomsAroundTheCursor()
    {
        // Issue #16 / ADR 0028.
        var cut = this.Render(Graph("Completed", "Running"), "Running");
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        host.ViewportWidth.ShouldBe(960);
        var (panX, _) = host.Pan;

        await cut.InvokeAsync(() => host.OnCanvasWheel(new WheelClaim(480, 270, 0, 100, 0, false)));

        host.Scale.ShouldBe(1 / CanvasCamera.WheelStepPer100Px, 0.0001);
        host.Pan.X.ShouldNotBe(panX);
    }

    [Fact]
    public async Task Cards_ShareOneMiddleLine_WhateverTheirHeight()
    {
        // Issue #22: no fixed positions, one line through the middles.
        var cut = this.Render(Graph("Completed", "Running"), "Running");
        var host = cut.FindComponent<FlowCanvasHost>().Instance;

        await cut.InvokeAsync(() => host.OnNodeHeights(new() { ["architect"] = 321, ["implementer"] = 150 }));

        host.Diagram.Nodes.OfType<RunNodeModel>().Select(n => n.Middle).Distinct().Count().ShouldBe(1);
    }

    [Fact]
    public async Task MovedCard_IsSaved_SurvivesEvents_AndAutoLayoutForgetsIt()
    {
        IReadOnlyDictionary<string, double[]>? saved = null;
        var cut = this.context.Render<RunGraph>(p => p
            .Add(x => x.Graph, Graph("Running", "Pending")).Add(x => x.RunState, "Running")
            .Add(x => x.Layout, new Dictionary<string, double[]> { ["architect"] = [0, 1] }).Add(x => x.OnLayoutChanged, l => saved = l));
        var host = cut.FindComponent<FlowCanvasHost>().Instance;
        var nodes = host.Diagram.Nodes.OfType<RunNodeModel>().ToDictionary(n => n.Id);
        (nodes["architect"].Middle - nodes["implementer"].Middle).ShouldBe(RunCanvasGraph.RowPitch);

        nodes["implementer"].SetPosition(nodes["implementer"].Position.X + 183, nodes["implementer"].Position.Y);
        await cut.InvokeAsync(() => host.OnNodeDragged.InvokeAsync(nodes["implementer"]));
        saved.ShouldNotBeNull()["implementer"].ShouldBe([0.5, 0]);
        saved.ShouldContainKey("architect");

        cut.Render(p => p.Add(x => x.Graph, Graph("Completed", "Running")));
        nodes["implementer"].Offset.ShouldBe([0.5, 0]);

        cut.FindAll("button").Single(b => b.TextContent == "Auto layout").Click();
        nodes.Values.ShouldAllBe(n => n.Offset[0] == 0 && n.Offset[1] == 0);
        saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task MeasuredCards_TakeTheirRealHeight()
    {
        var cut = this.Render(Graph("Completed", "Running"), "Running");
        var host = cut.FindComponent<FlowCanvasHost>().Instance;

        await cut.InvokeAsync(() => host.OnNodeHeights(new() { ["architect"] = 321 }));

        host.Diagram.Nodes.Single(n => n.Id == "architect").Size!.Height.ShouldBe(321);
    }

    [Fact]
    public void Approval_IsSentBackInWords()
    {
        // ADR 0031: a plan goes back with feedback, typed in the dialog.
        string? writes = null;
        var graph = Graph("Completed", "WaitingForUser");
        graph = graph with { Nodes = [graph.Nodes[0], Node("requirements-approval", "WaitingForUser") with { Role = "approval" }], Edges = [new("architect", "requirements-approval", null, false)] };
        var question = new QuestionDto(Guid.NewGuid(), "requirements-approval", "Approve?", ["approve"], "Ask", null, DateTimeOffset.UtcNow, null, false, null, true);

        var cut = this.context.Render<RunGraph>(p => p
            .Add(x => x.Graph, graph).Add(x => x.RunState, "WaitingForUser")
            .Add(x => x.Questions, [question]).Add(x => x.OnWrite, id => writes = id));
        cut.Find(".wf-node.WAITING_FOR_APPROVAL").QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Request changes…").Click();

        cut.WaitForAssertion(() => writes.ShouldBe("requirements-approval"));
        RunCardMapper.DialogQuestion(graph, [question]).ShouldBeNull();
    }

    [Fact]
    public void Approval_IsDecidedOnItsCard()
    {
        (string, string)? decided = null;
        var graph = Graph("Completed", "WaitingForUser") with { };
        graph = graph with { Nodes = [graph.Nodes[0], Node("requirements-approval", "WaitingForUser") with { AgentName = "approval" }], Edges = [new("architect", "requirements-approval", null, false)] };
        var question = new QuestionDto(Guid.NewGuid(), "requirements-approval", "Approve?", ["Approve", "Revise"], "Ask", null, DateTimeOffset.UtcNow, null, false);

        var cut = this.context.Render<RunGraph>(p => p
            .Add(x => x.Graph, graph).Add(x => x.RunState, "WaitingForUser")
            .Add(x => x.Questions, [question]).Add(x => x.OnAnswer, a => decided = a));
        cut.Find(".wf-node.WAITING_FOR_APPROVAL").QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Revise").Click();

        cut.WaitForAssertion(() => decided.ShouldBe(("requirements-approval", "Revise")));
        RunCardMapper.DialogQuestion(graph, [question]).ShouldBeNull();
    }

    [Fact]
    public void Preview_WithoutARun_MarksTheStepsThatAsk()
    {
        // ADR 0024: a step whose question expects a typed answer is marked.
        var graph = Graph("Pending", "Pending");
        graph = graph with { Nodes = [graph.Nodes[0], graph.Nodes[1] with { HasQuestion = true, IsFreeTextQuestion = true }] };

        var cut = this.Render(graph, null);

        cut.Find("[data-node=implementer]").TextContent.ShouldContain("asks free text");
        cut.FindAll(".flow-live-run").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("Focus active");
    }

    [Fact]
    public void Error_IsShownOnTheCard()
    {
        NodeRunDto run = new(Guid.NewGuid(), "implementer", "Implementer", "implementer", "Failed", 1, null, null, null, "timeout after 120s");
        var cut = this.context.Render<RunGraph>(p => p
            .Add(x => x.Graph, Graph("Completed", "Running")).Add(x => x.NodeRuns, [run]).Add(x => x.RunState, "Failed"));

        var card = cut.Find(".wf-node.FAILED").TextContent;
        card.ShouldContain("timeout after 120s");
        card.ShouldContain("iter 2");
    }

    [Theory]
    [InlineData("implementer")]
    [InlineData("architect")]
    public void LoopEdge_IsDrawnWithItsLabel(string from)
    {
        var graph = Graph("Completed", "Running");
        var cut = this.Render(graph with { Edges = [.. graph.Edges, new GraphEdgeDto(from, "architect", "revise", true)] }, "Running");

        cut.FindAll("g.diagram-link").Count.ShouldBe(2);
        cut.Find(".wf-edge-label").TextContent.ShouldBe("revise");
    }

    private static GraphNodeDto Node(string id, string state) =>
        new(id, char.ToUpperInvariant(id[0]) + id[1..], id, id, "stub", false, state);

    private static GraphDto Graph(string architect, string implementer) => new(
        "sample-1", "Architect -> Implementer", "Test graph", "OnTaskCreated",
        [Node("architect", architect), Node("implementer", implementer)],
        [new GraphEdgeDto("architect", "implementer", null, false)],
        "flowchart TD");

    private IRenderedComponent<RunGraph> Render(GraphDto graph, string? state) =>
        this.context.Render<RunGraph>(p => p.Add(x => x.Graph, graph).Add(x => x.RunState, state));
}
