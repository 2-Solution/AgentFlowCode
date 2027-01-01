namespace AgentFlowCode.Web.Services;

using System.Globalization;
using System.Text;
using System.Web;
using AgentFlowCode.Api.Contracts;
using Box = AgentFlowCode.Web.Services.GraphLayout.Box;
using Segment = AgentFlowCode.Web.Services.GraphLayout.Segment;

/// <summary>
/// Renders a <see cref="GraphDto"/> as a static SVG flowchart. Server-side
/// and dependency-free (issue #2, layout ADR 0017): the graphical view no
/// longer needs Mermaid or a CDN script — the SVG ships with the response,
/// node positions come from a layered layout computed from the graph
/// structure itself, and the status colors come from the styleguide tokens
/// via CSS classes.
/// Forward edges (issue #8) are routed so they do not run through node
/// boxes or other edges where that is avoidable: a straight line when the
/// row matches, otherwise a smooth mid-x curve whose vertical run happens
/// inside a column corridor (the node-free strip between two columns).
/// Edges leaving or entering the same node get per-edge port offsets, edges
/// between the same layer pair get per-edge horizontal mid positions, and
/// when no corridor position fits an orthogonal detour jogs around the
/// blocking boxes. Loop and back edges keep their curved
/// around-the-graph routing, lifted above any node box in the way.
/// All choices are made in deterministic iteration order, so the same
/// graph always exports to the same SVG.
/// </summary>
public static class GraphSvgExporter
{
    // Layout constants and the layered layout itself live in GraphLayout
    // (ADR 0025) so the exporter, the run canvas and the editor canvas all
    // agree on the geometry.
    private const int NodeWidth = GraphLayout.NodeWidth;
    private const int NodeHeight = GraphLayout.NodeHeight;
    private const int ColumnGap = GraphLayout.ColumnGap;
    private const int RowGap = GraphLayout.RowGap;
    private const int Margin = GraphLayout.Margin;

    /// <summary>Free vertical strip between two node columns.</summary>
    private const int CorridorWidth = ColumnGap - NodeWidth;

    /// <summary>Distance a detour jog keeps from the node box it goes around.</summary>
    private const int DetourClearance = 14;

    /// <summary>Distance between the ports of two edges on the same node edge.</summary>
    private const int PortSpread = 12;

    /// <summary>
    /// Node boxes are inflated by this margin before hit tests, so edges
    /// graze boxes instead of touching them and the sampled curve checks
    /// stay on the safe side.
    /// </summary>
    private const int HitMargin = 6;

    private const int CurveSamples = 24;

    /// <summary>
    /// Horizontal mid positions tried for the vertical run, in preference
    /// order; the index distributes the edges of one layer pair across the
    /// corridor so their vertical runs do not coincide.
    /// </summary>
    private static readonly int[] SpreadOffsets = [0, 16, -16, 32, -32];

    public static string Export(GraphDto graph, string? activeNodeId = null)
    {
        var layout = GraphLayout.Compute(
            graph.Nodes.Select(n => n.Id).ToList(),
            graph.Edges.Select(e => (e.From, e.To, e.IsLoop)).ToList());
        var positions = layout.Positions.ToDictionary(p => p.Key, p => p.Value);
        var ranks = layout.Ranks.ToDictionary(r => r.Key, r => r.Value);
        var width = layout.Width;
        var height = layout.Height;

        var markerId = $"graph-arrow-{Guid.NewGuid():N}";

        var sb = new StringBuilder();
        sb.Append("<svg viewBox=\"0 0 ").Append(width).Append(' ').Append(height)
            .Append("\" width=\"").Append(width).Append("\" height=\"").Append(height)
            .Append("\" role=\"img\" aria-label=\"").Append(Escape(graph.Title)).Append(" graph\">");
        sb.Append("<defs>")
            .Append("<marker id=\"").Append(markerId).Append("\" markerWidth=\"8\" markerHeight=\"8\" refX=\"7\" refY=\"3\" orient=\"auto\">")
            .Append("<path d=\"M0,0 L7,3 L0,6 z\" fill=\"var(--text-muted)\"/></marker>")
            .Append("<marker id=\"").Append(markerId).Append("-loop\" markerWidth=\"8\" markerHeight=\"8\" refX=\"7\" refY=\"3\" orient=\"auto\">")
            .Append("<path d=\"M0,0 L7,3 L0,6 z\" fill=\"var(--status-waiting)\"/></marker>")
            .Append("</defs>");

        // Forward edges first get their port offsets and their per-edge
        // spread index within the layer pair; then every edge is routed in
        // order, each one knowing the segments of the edges before it so it
        // can prefer a route that crosses none of them.
        var routes = ForwardRoutes(graph, positions, ranks);
        var placed = new List<IReadOnlyList<Segment>>();

        for (var i = 0; i < graph.Edges.Count; i++)
        {
            var edge = graph.Edges[i];
            if (edge.IsLoop || GraphLayout.RankOf(ranks, edge.To) <= GraphLayout.RankOf(ranks, edge.From))
            {
                // Loops (and any edge a DFS cycle pass classified as a back
                // edge, or a same-layer edge) are routed around the nodes
                // instead of drawn as a straight line.
                sb.Append("<path class=\"graph-edge").Append(edge.IsLoop ? " graph-edge-loop" : " graph-edge-back")
                    .Append("\" d=\"").Append(LoopPath(graph, edge, positions))
                    .Append("\" marker-end=\"url(#").Append(markerId).Append(edge.IsLoop ? "-loop" : string.Empty)
                    .Append(")\"/>");
                if (edge.IsLoop)
                {
                    var (labelX, labelY) = LoopLabelPosition(graph, edge, positions);
                    sb.Append("<text class=\"graph-edge-label\" x=\"").Append(labelX).Append("\" y=\"").Append(labelY)
                        .Append("\">").Append(Escape(edge.Label ?? "loop")).Append("</text>");
                }
            }
            else
            {
                var route = RouteForward(graph, edge, routes[i], positions, ranks, placed);
                placed.Add(route.Segments);
                if (route.Segments.Length == 1)
                {
                    var s = route.Segments[0];
                    sb.Append("<line class=\"graph-edge\" x1=\"").Append(Fmt(s.X1)).Append("\" y1=\"").Append(Fmt(s.Y1))
                        .Append("\" x2=\"").Append(Fmt(s.X2)).Append("\" y2=\"").Append(Fmt(s.Y2))
                        .Append("\" marker-end=\"url(#").Append(markerId).Append(")\"/>");
                }
                else
                {
                    sb.Append("<path class=\"graph-edge\" d=\"").Append(PolylinePath(route.Segments))
                        .Append("\" marker-end=\"url(#").Append(markerId).Append(")\"/>");
                }
            }
        }

        foreach (var node in graph.Nodes)
        {
            var (left, top) = positions.TryGetValue(node.Id, out var position) ? position : (0, 0);
            var isActive = node.Id == activeNodeId;
            sb.Append("<g class=\"graph-node state-").Append(node.State.ToLowerInvariant())
                .Append(node.IsParallel ? " graph-node-fork" : string.Empty)
                .Append(isActive ? " is-active" : string.Empty)
                .Append("\" transform=\"translate(").Append(left).Append(',').Append(top).Append(")\">");
            sb.Append("<rect width=\"").Append(NodeWidth).Append("\" height=\"").Append(NodeHeight).Append("\" rx=\"8\"/>");
            sb.Append("<text class=\"graph-node-title\" x=\"12\" y=\"24\">")
                .Append(Escape(node.Title + ForkMarker(node) + QuestionMarker(node))).Append("</text>");
            if (node.IsParallel)
            {
                sb.Append("<text class=\"graph-node-meta\" x=\"12\" y=\"44\">parallel fork: branches split and rejoin</text>");
            }
            else
            {
                sb.Append("<text class=\"graph-node-meta\" x=\"12\" y=\"44\">")
                    .Append("<tspan class=\"mono\">").Append(Escape(node.AgentName)).Append("</tspan> / ")
                    .Append(Escape(node.Role)).Append("</text>");
            }

            sb.Append("</g>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Marker for a parallel fork node in the node title (the join is where the branch edges remeet).</summary>
    private static string ForkMarker(GraphNodeDto node) => node.IsParallel ? " (∥)" : string.Empty;

    /// <summary>Question marker: "(?)" for a question node, "(?✎)" when it
    /// expects a typed free-text answer (ADR 0024).</summary>
    private static string QuestionMarker(GraphNodeDto node) =>
        node.HasQuestion ? (node.IsFreeTextQuestion ? " (?✎)" : " (?)") : string.Empty;

    // ------------------------------------------------------------------
    // Edge routing (issue #8).
    // ------------------------------------------------------------------

    private sealed record Route(Segment[] Segments);

    /// <summary>
    /// Departure and arrival port plus the corridor spread index for every
    /// forward edge, indexed by edge position in <c>graph.Edges</c>.
    /// </summary>
    private sealed record ForwardRoute(int DepartureY, int ArrivalY, int SpreadIndex);

    /// <summary>
    /// Port and spread assignment for all forward edges:
    /// <list type="number">
    /// <item>Edges leaving the same node spread their departure ports
    /// around the node's middle (ordered by target row), edges entering
    /// the same node spread their arrival ports (ordered by source
    /// row).</item>
    /// <item>Edges between the same layer pair get consecutive spread
    /// indexes (ordered by departure and arrival row), which selects
    /// distinct mid positions inside the corridor so their vertical runs
    /// do not coincide.</item>
    /// </list>
    /// Everything is ordered by stable keys, so the assignment — like the
    /// whole export — is deterministic.
    /// </summary>
    private static Dictionary<int, ForwardRoute> ForwardRoutes(
        GraphDto graph,
        Dictionary<string, (int Left, int Top)> positions,
        Dictionary<string, int> ranks)
    {
        var forwardIndexes = new List<int>();
        for (var i = 0; i < graph.Edges.Count; i++)
        {
            var edge = graph.Edges[i];
            if (!edge.IsLoop && GraphLayout.RankOf(ranks, edge.To) > GraphLayout.RankOf(ranks, edge.From))
            {
                forwardIndexes.Add(i);
            }
        }

        var departure = new Dictionary<int, int>();
        var arrival = new Dictionary<int, int>();

        // Edges sharing a source node fan out from distinct ports.
        foreach (var group in forwardIndexes.GroupBy(i => graph.Edges[i].From))
        {
            var ordered = group
                .OrderBy(i => NodeMidY(positions, graph.Edges[i].To))
                .ThenBy(i => graph.Edges[i].To)
                .ToList();
            AssignPorts(positions, graph.Edges, ordered, departure, targetRow: false);
        }

        // Edges sharing a target node fan in to distinct ports.
        foreach (var group in forwardIndexes.GroupBy(i => graph.Edges[i].To))
        {
            var ordered = group
                .OrderBy(i => NodeMidY(positions, graph.Edges[i].From))
                .ThenBy(i => graph.Edges[i].From)
                .ToList();
            AssignPorts(positions, graph.Edges, ordered, arrival, targetRow: true);
        }

        // Edges between the same layer pair share the corridor: hand out
        // the spread indexes in row order.
        var spread = new Dictionary<int, int>();
        foreach (var group in forwardIndexes.GroupBy(i => (GraphLayout.RankOf(ranks, graph.Edges[i].From), GraphLayout.RankOf(ranks, graph.Edges[i].To))))
        {
            var ordered = group
                .OrderBy(i => departure.GetValueOrDefault(i, NodeMidY(positions, graph.Edges[i].From)))
                .ThenBy(i => arrival.GetValueOrDefault(i, NodeMidY(positions, graph.Edges[i].To)))
                .ThenBy(i => graph.Edges[i].From)
                .ThenBy(i => graph.Edges[i].To)
                .ToList();
            for (var slot = 0; slot < ordered.Count; slot++)
            {
                spread[ordered[slot]] = slot;
            }
        }

        var routes = new Dictionary<int, ForwardRoute>();
        foreach (var i in forwardIndexes)
        {
            routes[i] = new ForwardRoute(
                departure.GetValueOrDefault(i, NodeMidY(positions, graph.Edges[i].From)),
                arrival.GetValueOrDefault(i, NodeMidY(positions, graph.Edges[i].To)),
                spread.GetValueOrDefault(i));
        }

        return routes;
    }

    /// <summary>
    /// Spreads the ports of the edges in one fan group around the node's
    /// middle port: slot i of n gets an offset of (i − (n−1)/2)·PortSpread,
    /// clamped to the node's edge. Single-edge groups keep the exact
    /// middle port.
    /// </summary>
    private static void AssignPorts(
        Dictionary<string, (int Left, int Top)> positions,
        IReadOnlyList<GraphEdgeDto> edges,
        List<int> ordered,
        Dictionary<int, int> ports,
        bool targetRow)
    {
        var count = ordered.Count;
        for (var slot = 0; slot < count; slot++)
        {
            var index = ordered[slot];
            var edge = edges[index];
            var anchor = targetRow ? edge.To : edge.From;
            var (_, top) = positions.GetValueOrDefault(anchor);
            var middle = top + NodeHeight / 2;
            var offset = (int)(PortSpread * (slot - (count - 1) / 2.0));
            ports[index] = Math.Clamp(middle + offset, top + 8, top + NodeHeight - 8);
        }
    }

    /// <summary>
    /// Routes one forward edge from the source's right edge to the
    /// target's left edge: straight when the row matches, otherwise a
    /// smooth mid-x curve through a corridor position that keeps the route
    /// clear of every other node box and crosses as few already-placed
    /// edges as possible; when no corridor position is clear, an
    /// orthogonal detour jogs around the blocking boxes.
    /// </summary>
    private static Route RouteForward(
        GraphDto graph,
        GraphEdgeDto edge,
        ForwardRoute route,
        Dictionary<string, (int Left, int Top)> positions,
        Dictionary<string, int> ranks,
        List<IReadOnlyList<Segment>> placed)
    {
        var (x1, _, x2, _) = EdgePoints(positions, edge.From, edge.To);
        var y1 = route.DepartureY;
        var y2 = route.ArrivalY;
        var boxes = NodeBoxes(graph, positions, edge.From, edge.To);

        if (y1 == y2 && GraphLayout.Clear([new Segment(x1, y1, x2, y2)], boxes))
        {
            return new Route([new Segment(x1, y1, x2, y2)]);
        }

        Segment[]? bestSegments = null;
        var bestMidX = 0.0;
        var bestCrossings = int.MaxValue;
        foreach (var midX in CandidateMidXs(x1, x2, GraphLayout.RankOf(ranks, edge.From), GraphLayout.RankOf(ranks, edge.To), route.SpreadIndex))
        {
            var segments = GraphLayout.SampleSegments(GraphLayout.CurvePoints((x1, y1), (midX, y1), (midX, y2), (x2, y2)));
            if (!GraphLayout.Clear(segments, boxes))
            {
                continue;
            }

            var crossings = Crossings(segments, placed);
            if (crossings < bestCrossings)
            {
                bestSegments = segments;
                bestMidX = midX;
                bestCrossings = crossings;
                if (crossings == 0)
                {
                    break;
                }
            }
        }

        if (bestSegments is not null)
        {
            return new Route(bestSegments);
        }

        // Orthogonal detour: walk the departure row right, jogging around
        // every blocking node box, drop to the arrival row inside the
        // corridor just before the target column (node-free ground) and
        // enter the target port from there.
        var targetLeft = positions.GetValueOrDefault(edge.To).Left;
        var approachX = targetLeft - CorridorWidth / 2.0;
        var segments2 = new List<Segment>();
        var end = WalkRight(x1, y1, approachX, boxes, segments2);
        segments2.Add(new Segment(end.X, end.Y, approachX, y2));
        segments2.Add(new Segment(approachX, y2, x2, y2));
        return new Route([.. segments2]);
    }

    /// <summary>
    /// Corridor mid positions in preference order: the corridors between
    /// the two layers ordered by distance from the geometric midpoint
    /// (ties by smaller x), each combined with the spread offsets in the
    /// order that starts with this edge's own spread offset.
    /// </summary>
    private static IEnumerable<double> CandidateMidXs(int x1, int x2, int fromRank, int toRank, int spreadIndex)
    {
        var baseMid = (x1 + x2) / 2.0;
        var corridors = new List<double>();
        for (var k = fromRank; k < toRank; k++)
        {
            corridors.Add(Margin + k * ColumnGap + NodeWidth + CorridorWidth / 2);
        }

        corridors.Sort((a, b) =>
        {
            var da = Math.Abs(a - baseMid).CompareTo(Math.Abs(b - baseMid));
            return da != 0 ? da : a.CompareTo(b);
        });

        var start = ((spreadIndex % SpreadOffsets.Length) + SpreadOffsets.Length) % SpreadOffsets.Length;
        var offsets = SpreadOffsets.Skip(start).Concat(SpreadOffsets.Take(start));
        foreach (var corridor in corridors)
        {
            foreach (var offset in offsets)
            {
                yield return corridor + Math.Clamp(offset, -(CorridorWidth / 2 - 6), CorridorWidth / 2 - 6);
            }
        }
    }

    /// <summary>
    /// Walks a horizontal run from (<paramref name="fromX"/>, <paramref
    /// name="fromY"/>) to <paramref name="toX"/> at the current height,
    /// jogging around every node box that blocks the run: the jog happens
    /// just before the box (inside the column corridor) and goes around
    /// the box's nearer edge at <see cref="DetourClearance"/> distance.
    /// A guard bounds the loop for pathological full columns.
    /// </summary>
    private static (double X, double Y) WalkRight(
        double fromX, double fromY, double toX, List<Box> boxes, List<Segment> segments)
    {
        var (cx, cy) = (fromX, fromY);
        for (var guard = 0; guard <= boxes.Count + 4; guard++)
        {
            Box? blocker = null;
            foreach (var box in boxes)
            {
                if (Math.Min(box.Right, toX) > Math.Max(box.Left, cx) + 0.5 && cy > box.Top && cy < box.Bottom)
                {
                    blocker = box;
                    break;
                }
            }

            if (blocker is not Box hit)
            {
                segments.Add(new Segment(cx, cy, toX, cy));
                return (toX, cy);
            }

            var jogX = Math.Max(hit.Left - HitMargin - 4, cx + 1);
            segments.Add(new Segment(cx, cy, jogX, cy));
            var jogY = cy >= (hit.Top + hit.Bottom) / 2
                ? hit.Bottom + DetourClearance
                : hit.Top - DetourClearance;
            segments.Add(new Segment(jogX, cy, jogX, jogY));
            (cx, cy) = (jogX, jogY);
        }

        segments.Add(new Segment(cx, cy, toX, cy));
        return (toX, cy);
    }

    private static (int X1, int Y1, int X2, int Y2) EdgePoints(
        Dictionary<string, (int Left, int Top)> positions, string fromId, string toId)
    {
        var from = positions.GetValueOrDefault(fromId);
        var to = positions.GetValueOrDefault(toId);
        return (from.Left + NodeWidth, from.Top + NodeHeight / 2, to.Left, to.Top + NodeHeight / 2);
    }

    private static int NodeMidY(Dictionary<string, (int Left, int Top)> positions, string nodeId) =>
        positions.GetValueOrDefault(nodeId).Top + NodeHeight / 2;

    /// <summary>
    /// The curved loop/back-edge path: over the top from the source's to
    /// the target's upper edge, lifted in deterministic steps until the
    /// arc stays clear of every node box between the two endpoints.
    /// </summary>
    private static string LoopPath(GraphDto graph, GraphEdgeDto edge, Dictionary<string, (int Left, int Top)> positions)
    {
        var from = positions.GetValueOrDefault(edge.From);
        var to = positions.GetValueOrDefault(edge.To);
        var x1 = from.Left + NodeWidth / 2;
        var y1 = from.Top;
        var x2 = to.Left + NodeWidth / 2;
        var y2 = to.Top;
        if (edge.From == edge.To)
        {
            return $"M{x1 - 30},{y1} C{x1 - 30},{y1 - 40} {x1 + 30},{y1 - 40} {x1 + 30},{y1}";
        }

        var midY = LoopMidY(graph, edge, positions, x1, y1, x2, y2);
        return $"M{x1},{y1} C{x1},{midY} {x2},{midY} {x2},{y2}";
    }

    /// <summary>Control height of the loop arc, lifted until the arc clears every other node box.</summary>
    private static int LoopMidY(
        GraphDto graph,
        GraphEdgeDto edge,
        Dictionary<string, (int Left, int Top)> positions,
        int x1, int y1, int x2, int y2)
    {
        var midY = Math.Min(y1, y2) - 36;
        var boxes = NodeBoxes(graph, positions, edge.From, edge.To);
        while (midY > 8 && !GraphLayout.Clear(GraphLayout.SampleSegments(GraphLayout.CurvePoints((x1, y1), (x1, midY), (x2, midY), (x2, y2))), boxes))
        {
            midY -= 40;
        }

        return midY;
    }

    private static (int X, int Y) LoopLabelPosition(
        GraphDto graph, GraphEdgeDto edge, Dictionary<string, (int Left, int Top)> positions)
    {
        var from = positions.GetValueOrDefault(edge.From);
        var to = positions.GetValueOrDefault(edge.To);
        var x = edge.From == edge.To ? from.Left + NodeWidth / 2 - 40 : (from.Left + to.Left) / 2 - 40;
        var y = edge.From == edge.To
            ? Math.Min(from.Top, to.Top) - 34
            : LoopMidY(graph, edge, positions, from.Left + NodeWidth / 2, from.Top, to.Left + NodeWidth / 2, to.Top) + 4;
        return (x, y);
    }

    // ------------------------------------------------------------------
    // Geometry helpers.
    // ------------------------------------------------------------------

    /// <summary>Node boxes of the whole graph except the given endpoints.</summary>
    private static List<Box> NodeBoxes(
        GraphDto graph,
        Dictionary<string, (int Left, int Top)> positions,
        params string[] exclude)
    {
        var excluded = new HashSet<string>(exclude);
        var boxes = new List<Box>();
        foreach (var node in graph.Nodes)
        {
            if (excluded.Contains(node.Id) || !positions.TryGetValue(node.Id, out var p))
            {
                continue;
            }

            boxes.Add(new Box(p.Left, p.Top, p.Left + NodeWidth, p.Top + NodeHeight));
        }

        return boxes;
    }

    private static int Crossings(IReadOnlyList<Segment> segments, List<IReadOnlyList<Segment>> placed)
    {
        var count = 0;
        foreach (var segment in segments)
        {
            foreach (var other in placed)
            {
                foreach (var candidate in other)
                {
                    if (SegmentsCross(segment, candidate))
                    {
                        count++;
                    }
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Proper segment crossing (strict straddle) or collinear overlap with
    /// positive length. Endpoint touches are not counted: fan-out edges
    /// share their origin without counting as a crossing.
    /// </summary>
    private static bool SegmentsCross(Segment a, Segment b)
    {
        var d1 = Cross(b, a.X1, a.Y1);
        var d2 = Cross(b, a.X2, a.Y2);
        var d3 = Cross(a, b.X1, b.Y1);
        var d4 = Cross(a, b.X2, b.Y2);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
        {
            return true;
        }

        if (d1 == 0 && d2 == 0 && d3 == 0 && d4 == 0)
        {
            // Collinear: an overlap with positive length is a crossing.
            return Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1) > 0.5
                || Math.Min(a.Y2, b.Y2) - Math.Max(a.Y1, b.Y1) > 0.5;
        }

        return false;
    }

    private static double Cross(Segment s, double x, double y) =>
        (s.X2 - s.X1) * (y - s.Y1) - (s.Y2 - s.Y1) * (x - s.X1);

    private static string PolylinePath(IReadOnlyList<Segment> segments)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            if (i == 0)
            {
                sb.Append("M").Append(Fmt(s.X1)).Append(',').Append(Fmt(s.Y1));
            }

            sb.Append(" L").Append(Fmt(s.X2)).Append(',').Append(Fmt(s.Y2));
        }

        return sb.ToString();
    }

    private static string Fmt(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Escape(string text) => HttpUtility.HtmlEncode(text);
}
