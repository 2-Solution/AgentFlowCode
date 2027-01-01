using AgentFlowCode.Web.Services;
using AgentFlowCode.Web.Services.Graph;
using Blazor.Diagrams.Core.Geometry;
using Shouldly;
using Xunit;

namespace AgentFlowCode.Web.Tests;

/// <summary>Where the edges of the editor canvas run (issue #21).</summary>
public sealed class EditorEdgeTests
{
    private static readonly CanvasEdgeInput Edges = new(
    [
        new("build", "code", false, null),
        new("build", "security", false, null),
        new("code", "merge", false, null),
        new("security", "merge", false, null),
        new("merge", "build", true, "fix"),
    ]);

    [Theory]
    [InlineData("build", "code")]
    [InlineData("build", "security")]
    [InlineData("code", "merge")]
    [InlineData("security", "merge")] // goes up; was drawn as a loop
    public void ForwardEdge_RunsFromTheRightMiddleToTheLeftMiddle(string from, string to)
    {
        var (path, source, target) = Path(from, to);

        path.ShouldStartWith(FormattableString.Invariant($"M {source.X + GraphLayout.NodeWidth} {source.Y + 37} C"));
        path.ShouldEndWith(FormattableString.Invariant($" {target.X - 10} {target.Y + 37}")); // the arrow is 10 wide
    }

    [Fact]
    public void Loop_RunsAboveEveryCardItPasses()
    {
        var (path, _, _) = Path("merge", "build");

        // "code" stands above both ends of the loop.
        var top = Diagram().Nodes.Min(n => n.Position.Y) - WorkflowPathGenerator.LoopLift;
        path.ShouldContain(FormattableString.Invariant($" {top} L"));
    }

    [Fact]
    public void Cards_OfARow_ShareTheirMiddle()
    {
        var nodes = Diagram().Nodes.ToDictionary(n => n.Id, n => n.GetBounds()!.Center.Y);

        nodes["build"].ShouldBe(nodes["merge"]);
        ((nodes["code"] + nodes["security"]) / 2).ShouldBe(nodes["build"]);
    }

    private static Blazor.Diagrams.BlazorDiagram Diagram() => CanvasDiagramFactory.Build(
        GraphLayout.Compute(["build", "code", "security", "merge"], [.. Edges.Edges.Select(e => (e.From, e.To, e.IsLoop))]),
        NodeCard.Empty,
        Edges);

    private static (string Path, Point Source, Point Target) Path(string from, string to)
    {
        var diagram = Diagram();
        var link = diagram.Links.OfType<CanvasLinkModel>().Single(l => l.From == from && l.To == to);
        var result = link.PathGenerator!.GetResult(
            diagram, link, [], link.Source.GetPosition(link, [])!, link.Target.GetPosition(link, [])!);
        return (result.FullPath.ToString(), Node(from), Node(to));

        Point Node(string id) => diagram.Nodes.Single(n => n.Id == id).Position;
    }
}
