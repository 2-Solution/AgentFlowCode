namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Services.Graph;
using AgentFlowCode.Web.Services.RunView;
using Blazor.Diagrams.Core.Geometry;
using Shouldly;
using Xunit;

/// <summary>The pure rules behind the run canvas (ADR 0030): edges, handoffs, focus and camera.</summary>
public sealed class RunViewLogicTests
{
    private static readonly RunEdge Forward = new("a", "b", null, false);
    private static readonly RunEdge Back = new("c", "b", "fix", true);

    [Fact]
    public void Edges_LeadThroughAForkToItsBranches()
    {
        var edges = RunCanvasGraph.Edges(Graph(
            [Node("a"), Node("fork") with { IsParallel = true }, Node("x"), Node("y")],
            [new("a", "fork", null, false), new("fork", "x", null, false), new("fork", "y", null, false)]));

        edges.Select(e => (e.From, e.To)).ShouldBe([("a", "x"), ("a", "y")]);
    }

    [Fact]
    public void Positions_NeverPutTwoCardsOnOnePlace()
    {
        string[] ids = ["architect", "requirements-approval", "orchestrator", "implementer", "code-review", "security-review", "consolidate", "final-architect", "ready-for-pr"];
        var positions = RunCanvasGraph.Positions(Graph([.. ids.Select(Node)], []));

        foreach (var (a, b) in ids.SelectMany((a, i) => ids.Skip(i + 1).Select(b => (positions[a], positions[b]))))
        {
            (Math.Abs(a.X - b.X) >= 262 || Math.Abs(a.Y - b.Y) >= 220).ShouldBeTrue();
        }
    }

    [Fact]
    public void Handoffs_HappenOnce_AndNotForARetry()
    {
        var running = States("COMPLETED", "RUNNING");
        RunEdgeFlow.Handoffs([Forward], null, running).ShouldBeEmpty();
        RunEdgeFlow.Handoffs([Forward], States("RUNNING", "PENDING"), running).ShouldBe([Forward]);
        RunEdgeFlow.Handoffs([Forward], running, running).ShouldBeEmpty();
        RunEdgeFlow.Handoffs([Forward], States("COMPLETED", "FAILED"), running).ShouldBeEmpty();
    }

    [Fact]
    public void Flows_AfterALoopFired_OnlyTheLoopFeedsItsTarget()
    {
        var states = States("COMPLETED", "RUNNING", "COMPLETED");

        RunEdgeFlow.Flows(Back, [Forward, Back], states).ShouldBeTrue();
        RunEdgeFlow.Flows(Forward, [Forward, Back], states).ShouldBeFalse();
    }

    [Theory]
    [InlineData("RUNNING", "WAITING_FOR_USER", "b")]
    [InlineData("FAILED", "RUNNING", "a")]
    [InlineData("RUNNING", "RUNNING", "a,b")]
    [InlineData("COMPLETED", "PENDING", "a")]
    public void Focus_PicksWhatNeedsAttentionFirst(string a, string b, string expected) =>
        string.Join(',', RunCanvasGraph.Focus([Card("a", a), Card("b", b)])).ShouldBe(expected);

    [Fact]
    public void Spotlight_ReadsAtFullSize_AndStaysInsideTheGraph()
    {
        var all = new Rectangle(0, 0, 3000, 1000);

        var (panX, panY, zoom) = CanvasCamera.Spotlight(all, new Rectangle(0, 400, 262, 600), 800, 600);

        zoom.ShouldBe(1);
        panX.ShouldBe(CanvasCamera.SpotlightPadding);
        ((panY + 500) * 1).ShouldBe(300);
    }

    [Fact]
    public void Spotlight_ShrinksForAGroupButNeverBelowReadingSize()
    {
        var all = new Rectangle(0, 0, 3000, 2000);

        CanvasCamera.Spotlight(all, new Rectangle(0, 0, 940, 200), 800, 600).Zoom.ShouldBe(0.8, 0.001);
        CanvasCamera.Spotlight(all, new Rectangle(0, 0, 2500, 200), 800, 600).Zoom.ShouldBe(CanvasCamera.MinSpotlightScale);
    }

    [Fact]
    public void FitAll_ShowsAGraphThatDoesNotStartAtTheOrigin()
    {
        var all = new Rectangle(500, 300, 2500, 1300);

        var (panX, panY, zoom) = CanvasCamera.FitAll(all, 800, 600);

        ((500 * zoom) + panX).ShouldBeGreaterThan(0);
        ((2500 * zoom) + panX).ShouldBeLessThan(800);
        ((300 * zoom) + panY).ShouldBeGreaterThan(0);
        ((1300 * zoom) + panY).ShouldBeLessThan(600);
    }

    [Fact]
    public void Map_TheConfirmedLastStep_IsAnApproval_AndTheFindingsStepIsNot()
    {
        // ADR 0031.
        RunCardMapper.KindOf(Node("end") with { Role = "terminal" }).ShouldBe(RunCardKind.System);
        RunCardMapper.KindOf(Node("end") with { Role = "terminal", HasQuestion = true }).ShouldBe(RunCardKind.Approval);
        RunCardMapper.KindOf(Node("merge") with { Role = "consolidate", HasQuestion = true }).ShouldBe(RunCardKind.System);
        RunCardMapper.Map(Node("a") with { HasQuestion = true, AsksOnlyIfNeeded = true }, null, null).Asks.ShouldBe("asks if unclear");
    }

    private static Dictionary<string, string> States(string a, string b, string c = "PENDING") => new() { ["a"] = a, ["b"] = b, ["c"] = c };

    private static GraphNodeDto Node(string id) => new(id, id, id, id, "stub", false, "Pending");

    private static GraphDto Graph(IReadOnlyList<GraphNodeDto> nodes, IReadOnlyList<GraphEdgeDto> edges) => new("w", "t", "d", "OnTaskCreated", nodes, edges, "");

    private static RunCard Card(string id, string state) => RunCardMapper.Map(Node(id), null, null) with { State = state };
}
