using System.Globalization;
using Blazor.Diagrams.Core;
using Blazor.Diagrams.Core.Anchors;
using Blazor.Diagrams.Core.Geometry;
using Blazor.Diagrams.Core.Models.Base;
using Blazor.Diagrams.Core.PathGenerators;
using SvgPathProperties;

namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// An anchor pinned to the top-center of a canvas node's box. Unlike a
/// <see cref="ShapeIntersectionAnchor"/> it does not follow the drag
/// intersection — loops and same-column edges always leave from and enter
/// to the top edge, exactly as the ADR 0025/0022 geometry does. Forward
/// edges attach at the same point; the horizontal cubic leaves toward the
/// target, so the run looks like the side-anchored original.
/// </summary>
public sealed class WorkflowAnchor : Anchor
{
    public WorkflowAnchor(CanvasNodeModel node)
        : base(node)
    {
        Node = node;
    }

    public CanvasNodeModel Node { get; }

    public override Point? GetPosition(BaseLinkModel link, Point[] route) => Compute();

    public override Point? GetPlainPosition() => Compute();

    private Point Compute()
    {
        var position = Node.Position;
        return new Point(position.X + GraphLayout.NodeWidth / 2.0, position.Y);
    }
}

/// <summary>
/// The ADR 0022/0025 edge routing as a Z.Blazor.Diagrams path generator:
/// self-loops arc 40px above the node's top edge, loop/back edges arc over
/// the top of both nodes (control lift 36px), same-column (parallel branch)
/// edges run as straight vertical spines and forward edges use the
/// horizontal cubic between the anchor points. Because the anchors are
/// <see cref="WorkflowAnchor"/>s pinned to the node boxes, dragging a node
/// re-routes its edges through the library's refresh chain. Pure — the
/// geometry is unit-tested without a diagram.
/// </summary>
public sealed class WorkflowPathGenerator : PathGenerator
{
    /// <summary>Control lift of loop/back edges above the higher node (ADR 0025).</summary>
    public const double LoopLift = 36;

    /// <summary>Half width of a self-loop arc (ADR 0025).</summary>
    public const double SelfLoopHalfWidth = 30;

    /// <summary>Lift of a self-loop arc above the node (ADR 0025).</summary>
    public const double SelfLoopLift = 40;

    public override PathGeneratorResult GetResult(Diagram diagram, BaseLinkModel link, Point[] route, Point source, Point target)
    {
        var (path, targetMarkerAngle) = Geometry(link, source, target, route, markerWidth: link.TargetMarker?.Width ?? 10);
        return new PathGeneratorResult(path, [], null, source, targetMarkerAngle, target);
    }

    /// <summary>
    /// The routed path of a link, given its two anchor points (and whether
    /// its target carries an arrow marker, whose width the last segment is
    /// trimmed by). Shared by the generator and the tests.
    /// </summary>
    /// <param name="link">The link (its loop flag and anchors pick the route).</param>
    /// <param name="source">The source anchor point.</param>
    /// <param name="target">The target anchor point.</param>
    /// <param name="route">The router's route points (empty by default).</param>
    /// <param name="markerWidth">Arrow marker width (0 when no marker).</param>
    public static CanvasGeometry.PathGeometry Geometry(BaseLinkModel link, Point source, Point target, Point[]? route = null, double markerWidth = 10)
    {
        var path = new SvgPath();
        var isSelfLoop = link.Source is WorkflowAnchor { Node: { } s } && link.Target is WorkflowAnchor { Node: { } t } && ReferenceEquals(s, t);
        if (isSelfLoop)
        {
            var mx = source.X;
            var cy = source.Y;
            path.AddMoveTo(mx - SelfLoopHalfWidth, cy)
                .AddCubicBezierCurve(mx - SelfLoopHalfWidth, cy - SelfLoopLift, mx + SelfLoopHalfWidth, cy - SelfLoopLift, mx + SelfLoopHalfWidth, cy);
        }
        else if (link is CanvasLinkModel { IsLoop: true } || IsBackEdge(link, source, target))
        {
            // Loop or back edge: arc over the top with the ADR 0025 lift.
            var midY = Math.Min(source.Y, target.Y) - LoopLift;
            path.AddMoveTo(source.X, source.Y)
                .AddCubicBezierCurve(source.X, midY, target.X, midY, target.X, target.Y);
        }
        else if (Math.Abs(source.X - target.X) < 0.5)
        {
            // Same column (parallel branches): straight vertical spine.
            var y1 = Math.Min(source.Y, target.Y);
            var y2 = Math.Max(source.Y, target.Y);
            path.AddMoveTo(source.X, y1).AddLineTo(source.X, y2);
        }
        else
        {
            // Forward edge: horizontal cubic from the source's side to the
            // target's side, control points at the horizontal midpoint.
            var cx = (source.X + target.X) / 2.0;
            path.AddMoveTo(source.X, source.Y)
                .AddCubicBezierCurve(cx, source.Y, cx, target.Y, target.X, target.Y);
        }

        double? angle = null;
        var points = new List<Point>(route ?? []) { source, target };
        if (link.TargetMarker is not null && points.Count >= 2)
        {
            angle = TargetMarkerAngle(points.ToArray(), markerWidth);
        }

        return new CanvasGeometry.PathGeometry(path, angle);
    }

    /// <summary>
    /// The rotation of the target arrow marker: the angle of the last route
    /// segment, with the tip pulled back by the marker width (the library's
    /// AdjustRouteForTargetMarker, exposed here for tests).
    /// </summary>
    public static double TargetMarkerAngle(Point[] route, double markerWidth)
    {
        var angleInRadians = Math.Atan2(route[^1].Y - route[^2].Y, route[^1].X - route[^2].X);
        var xChange = markerWidth * Math.Cos(angleInRadians);
        var yChange = markerWidth * Math.Sin(angleInRadians);
        route[^1] = new Point(route[^1].X - xChange, route[^1].Y - yChange);
        return angleInRadians * 180 / Math.PI;
    }

    /// <summary>
    /// True when the target sits above the source: in the left-to-right
    /// layered layout a forward edge never goes up a rank, so an upward
    /// edge is a back edge (a loop the layout already classified is handled
    /// by the flag).
    /// </summary>
    private static bool IsBackEdge(BaseLinkModel link, Point source, Point target)
    {
        if (link.Source is not WorkflowAnchor || link.Target is not WorkflowAnchor)
        {
            return false;
        }

        return target.Y < source.Y - 0.5;
    }
}
