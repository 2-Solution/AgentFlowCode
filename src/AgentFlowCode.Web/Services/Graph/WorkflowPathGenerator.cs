using System.Globalization;
using Blazor.Diagrams.Core;
using Blazor.Diagrams.Core.Anchors;
using Blazor.Diagrams.Core.Geometry;
using Blazor.Diagrams.Core.Models.Base;
using Blazor.Diagrams.Core.PathGenerators;
using SvgPathProperties;
using AgentFlowCode.Web.Services.RunView;

namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// Pins an edge to the middle of a card's side: edges leave on the right and
/// enter on the left (issue #21).
/// </summary>
public sealed class WorkflowAnchor(CanvasNodeModel node, bool isSource) : Anchor(node)
{
    public CanvasNodeModel Node { get; } = node;

    public override Point? GetPosition(BaseLinkModel link, Point[] route) => this.Compute();

    public override Point? GetPlainPosition() => this.Compute();

    private Point Compute() => new(
        this.Node.Position.X + (isSource ? this.Node.Size!.Width : 0),
        this.Node.Position.Y + (this.Node.Size!.Height / 2));
}

/// <summary>
/// The edge paths of the editor canvas; the same shapes as on the run canvas
/// (<see cref="RunEdgePath"/>). Only a declared loop runs over the top, above
/// every card between its ends; the direction of an edge never decides that.
/// </summary>
public sealed class WorkflowPathGenerator : PathGenerator
{
    /// <summary>Distance of a loop's level run from the cards below it.</summary>
    public const double LoopLift = 36;

    /// <summary>Distance between the level runs of two loops.</summary>
    public const double LoopSpacing = 16;

    public override PathGeneratorResult GetResult(Diagram diagram, BaseLinkModel link, Point[] route, Point source, Point target)
    {
        // The library draws the arrow from the given point on, so the path
        // ends where the arrow begins and its tip touches the card.
        var end = new Point(target.X - (link.TargetMarker?.Width ?? 0), target.Y);
        var blocked = diagram.Nodes.Where(n => n.Size is not null && n.Position.X > source.X && n.Position.X + n.Size.Width < target.X
            && RunEdgePath.Passes(source.X, source.Y, target.X, target.Y, n.Position.X, n.Position.Y, n.Size.Width, n.Size.Height)).ToList();
        var path = link is CanvasLinkModel { IsLoop: true }
            ? RunEdgePath.Loop(source.X, source.Y, end.X, end.Y, LoopTop(diagram, link, source, target))
            : blocked.Count > 0
            ? RunEdgePath.Below(source.X, source.Y, end.X, end.Y, blocked.Max(n => n.Position.Y + n.Size!.Height) + RunEdgePath.Clearance)
            : RunEdgePath.Forward(source.X, source.Y, end.X, end.Y);
        return new PathGeneratorResult(new SvgPath(path), [], null, source, 0, end);
    }

    private static double LoopTop(Diagram diagram, BaseLinkModel link, Point source, Point target)
    {
        var left = Math.Min(source.X, target.X);
        var right = Math.Max(source.X, target.X);
        var passed = diagram.Nodes
            .Where(n => n.Size is not null && n.Position.X < right && n.Position.X + n.Size.Width > left)
            .Select(n => n.Position.Y)
            .DefaultIfEmpty(Math.Min(source.Y, target.Y));
        var index = diagram.Links.OfType<CanvasLinkModel>().Where(l => l.IsLoop).TakeWhile(l => !ReferenceEquals(l, link)).Count();
        return passed.Min() - LoopLift - (index * LoopSpacing);
    }
}
