namespace AgentFlowCode.Web.Services;

using System.Globalization;
using System.Text;
using System.Web;
using AgentFlowCode.Api.Contracts;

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
    private const int NodeWidth = 180;
    private const int NodeHeight = 64;
    private const int ColumnGap = 260;
    private const int RowGap = 120;
    private const int Margin = 20;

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
        var ranks = Ranks(graph);
        var positions = Layout(graph, ranks, out var width, out var height);

        // Loop and back edges arc over the top of the graph. When nodes
        // stand in the arc's way the lift needs room above the topmost
        // row: shift the whole canvas down by the required headroom so the
        // arcs stay inside the viewBox and clear of every box.
        var headroom = LoopHeadroom(graph, ranks, positions);
        if (headroom > 0)
        {
            foreach (var id in positions.Keys.ToList())
            {
                var (left, top) = positions[id];
                positions[id] = (left, top + headroom);
            }

            height += headroom;
        }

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
            if (edge.IsLoop || RankOf(ranks, edge.To) <= RankOf(ranks, edge.From))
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

    /// <summary>
    /// Layered layout computed from the graph structure (ADR 0017), no
    /// external layout library:
    /// <list type="number">
    /// <item>Rank every node with its longest-path depth from the graph
    /// roots. A DFS pass (gray/black coloring, insertion order) first
    /// classifies the edges that close a cycle — declared loop edges and
    /// any edge pointing back to a node on the current path — as back
    /// edges; the remaining edges form a DAG which is layered Kahn-style:
    /// roots sit at rank 0, every other node one below its deepest
    /// predecessor.</item>
    /// <item>Order the nodes within a layer by first-discovery order; the
    /// graph's node order breaks every tie, so the layout is
    /// deterministic.</item>
    /// <item>Layers become columns left to right; within a column nodes
    /// stack top to bottom and the column is centered vertically, so a
    /// fork's branch heads sit side by side and the fan-in successor
    /// sits centered after them.</item>
    /// </list>
    /// </summary>
    private static Dictionary<string, (int Left, int Top)> Layout(
        GraphDto graph, Dictionary<string, int> ranks, out int width, out int height)
    {
        var layerOf = new SortedDictionary<int, List<GraphNodeDto>>();
        foreach (var node in graph.Nodes)
        {
            var rank = ranks.TryGetValue(node.Id, out var r) ? r : 0;
            if (!layerOf.TryGetValue(rank, out var layer))
            {
                layerOf[rank] = layer = [];
            }

            layer.Add(node);
        }

        var rows = layerOf.Count > 0 ? layerOf.Values.Max(l => l.Count) : 1;
        var layerCount = Math.Max(1, layerOf.Count);
        width = Margin + (layerCount - 1) * ColumnGap + NodeWidth + Margin;
        height = Margin + (rows - 1) * RowGap + NodeHeight + Margin;

        var positions = new Dictionary<string, (int Left, int Top)>();
        foreach (var (rank, layer) in layerOf)
        {
            // Center the column vertically against the tallest one.
            var offset = (rows - layer.Count) * RowGap / 2;
            for (var i = 0; i < layer.Count; i++)
            {
                positions[layer[i].Id] = (Margin + rank * ColumnGap, Margin + offset + i * RowGap);
            }
        }

        return positions;
    }

    /// <summary>Longest-path rank per node over the acyclic edge set.</summary>
    private static Dictionary<string, int> Ranks(GraphDto graph)
    {
        var successors = SuccessorsWithoutBackEdges(graph);
        var indegree = graph.Nodes.ToDictionary(n => n.Id, _ => 0);
        foreach (var edges in successors.Values)
        {
            foreach (var to in edges)
            {
                indegree[to]++;
            }
        }

        var ranks = new Dictionary<string, int>();
        var queue = new List<string>();
        foreach (var node in graph.Nodes)
        {
            if (indegree[node.Id] == 0)
            {
                ranks[node.Id] = 0;
                queue.Add(node.Id);
            }
        }

        for (var head = 0; head < queue.Count; head++)
        {
            var from = queue[head];
            ranks.TryGetValue(from, out var rank);
            if (!successors.TryGetValue(from, out var targets))
            {
                continue;
            }

            foreach (var to in targets)
            {
                var candidate = rank + 1;
                if (!ranks.TryGetValue(to, out var current) || candidate > current)
                {
                    ranks[to] = candidate;
                }

                if (--indegree[to] == 0)
                {
                    queue.Add(to);
                }
            }
        }

        // Defensive: after removing back edges the graph is acyclic, so
        // every node is ranked; nodes outside any edge keep rank 0 anyway.
        foreach (var node in graph.Nodes)
        {
            ranks.TryAdd(node.Id, 0);
        }

        return ranks;
    }

    /// <summary>
    /// Successor lists without the edges that close a cycle: declared loop
    /// edges and, found by a gray/black DFS in insertion order, any edge
    /// back to a node on the current path. The remainder is a DAG.
    /// </summary>
    private static Dictionary<string, List<string>> SuccessorsWithoutBackEdges(GraphDto graph)
    {
        var all = new Dictionary<string, List<string>>();
        foreach (var node in graph.Nodes)
        {
            all[node.Id] = [];
        }

        foreach (var edge in graph.Edges)
        {
            if (!edge.IsLoop && edge.From != edge.To && all.ContainsKey(edge.From) && all.ContainsKey(edge.To))
            {
                all[edge.From].Add(edge.To);
            }
        }

        const int White = 0, Gray = 1, Black = 2;
        var color = graph.Nodes.ToDictionary(n => n.Id, _ => White);
        var backEdges = new HashSet<(string From, string To)>();

        foreach (var root in graph.Nodes)
        {
            if (color[root.Id] != White)
            {
                continue;
            }

            var stack = new Stack<(string Node, IEnumerator<string> Edges)>();
            color[root.Id] = Gray;
            stack.Push((root.Id, all[root.Id].GetEnumerator()));
            while (stack.Count > 0)
            {
                var (node, edges) = stack.Peek();
                if (!edges.MoveNext())
                {
                    color[node] = Black;
                    stack.Pop();
                    edges.Dispose();
                    continue;
                }

                var target = edges.Current;
                if (color[target] == Gray)
                {
                    backEdges.Add((node, target));
                }
                else if (color[target] == White)
                {
                    color[target] = Gray;
                    stack.Push((target, all[target].GetEnumerator()));
                }
            }
        }

        var result = new Dictionary<string, List<string>>();
        foreach (var (from, targets) in all)
        {
            result[from] = targets.Where(t => !backEdges.Contains((from, t))).ToList();
        }

        return result;
    }

    private static int RankOf(Dictionary<string, int> ranks, string nodeId) =>
        ranks.GetValueOrDefault(nodeId);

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
            if (!edge.IsLoop && RankOf(ranks, edge.To) > RankOf(ranks, edge.From))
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
        foreach (var group in forwardIndexes.GroupBy(i => (RankOf(ranks, graph.Edges[i].From), RankOf(ranks, graph.Edges[i].To))))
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

        if (y1 == y2 && Clear([new Segment(x1, y1, x2, y2)], boxes))
        {
            return new Route([new Segment(x1, y1, x2, y2)]);
        }

        Segment[]? bestSegments = null;
        var bestMidX = 0.0;
        var bestCrossings = int.MaxValue;
        foreach (var midX in CandidateMidXs(x1, x2, RankOf(ranks, edge.From), RankOf(ranks, edge.To), route.SpreadIndex))
        {
            var segments = SampleSegments(CurvePoints((x1, y1), (midX, y1), (midX, y2), (x2, y2)));
            if (!Clear(segments, boxes))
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
        while (midY > 8 && !Clear(SampleSegments(CurvePoints((x1, y1), (x1, midY), (x2, midY), (x2, y2))), boxes))
        {
            midY -= 40;
        }

        return midY;
    }

    /// <summary>
    /// Extra space above the topmost row that the loop/back-edge arcs need
    /// to stay clear of the node boxes and the viewBox top: the smallest
    /// arc control height over all loop edges, lifted (unbounded, the
    /// canvas grows) until every arc is clear.
    /// </summary>
    private static int LoopHeadroom(GraphDto graph, Dictionary<string, int> ranks, Dictionary<string, (int Left, int Top)> positions)
    {
        var minControl = 12;
        foreach (var edge in graph.Edges)
        {
            if (!edge.IsLoop && RankOf(ranks, edge.To) > RankOf(ranks, edge.From))
            {
                continue;
            }

            var from = positions.GetValueOrDefault(edge.From);
            var to = positions.GetValueOrDefault(edge.To);
            var x1 = from.Left + NodeWidth / 2;
            var y1 = from.Top;
            var x2 = to.Left + NodeWidth / 2;
            var y2 = to.Top;
            if (edge.From == edge.To)
            {
                // Self-loop: fixed arc 40 above the node's top edge.
                minControl = Math.Min(minControl, y1 - 40);
                continue;
            }

            var control = Math.Min(y1, y2) - 36;
            var boxes = NodeBoxes(graph, positions, edge.From, edge.To);
            for (var guard = 0;
                 guard < 200 && !Clear(SampleSegments(CurvePoints((x1, y1), (x1, control), (x2, control), (x2, y2))), boxes);
                 guard++)
            {
                control -= 40;
            }

            minControl = Math.Min(minControl, control);
        }

        return Math.Max(0, 12 - minControl);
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

    private sealed record Segment(double X1, double Y1, double X2, double Y2);

    private sealed record Box(double Left, double Top, double Right, double Bottom);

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

    private static Box Inflate(Box box, double margin) =>
        new(box.Left - margin, box.Top - margin, box.Right + margin, box.Bottom + margin);

    /// <summary>True when no segment of the polyline enters an inflated node box.</summary>
    private static bool Clear(Segment[] segments, List<Box> boxes)
    {
        foreach (var segment in segments)
        {
            foreach (var box in boxes)
            {
                if (SegmentHitsBox(segment, Inflate(box, HitMargin)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Liang-Barsky segment/box intersection.</summary>
    private static bool SegmentHitsBox(Segment s, Box b)
    {
        var tMin = 0.0;
        var tMax = 1.0;
        double[] d = [s.X2 - s.X1, s.Y2 - s.Y1];
        double[] p = [s.X1, s.Y1];
        double[] min = [b.Left, b.Top];
        double[] max = [b.Right, b.Bottom];
        for (var axis = 0; axis < 2; axis++)
        {
            if (Math.Abs(d[axis]) < 1e-9)
            {
                if (p[axis] < min[axis] || p[axis] > max[axis])
                {
                    return false;
                }
            }
            else
            {
                var t1 = (min[axis] - p[axis]) / d[axis];
                var t2 = (max[axis] - p[axis]) / d[axis];
                if (t1 > t2)
                {
                    (t1, t2) = (t2, t1);
                }

                tMin = Math.Max(tMin, t1);
                tMax = Math.Min(tMax, t2);
                if (tMin > tMax)
                {
                    return false;
                }
            }
        }

        return true;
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

    /// <summary>Points along the cubic bezier, endpoints included.</summary>
    private static List<(double X, double Y)> CurvePoints(
        (double X, double Y) p0, (double X, double Y) c1, (double X, double Y) c2, (double X, double Y) p3)
    {
        var points = new List<(double X, double Y)> { p0 };
        for (var i = 1; i < CurveSamples; i++)
        {
            var t = (double)i / CurveSamples;
            var u = 1 - t;
            var x = (u * u * u * p0.X) + (3 * u * u * t * c1.X) + (3 * u * t * t * c2.X) + (t * t * t * p3.X);
            var y = (u * u * u * p0.Y) + (3 * u * u * t * c1.Y) + (3 * u * t * t * c2.Y) + (t * t * t * p3.Y);
            points.Add((x, y));
        }

        points.Add(p3);
        return points;
    }

    private static Segment[] SampleSegments(List<(double X, double Y)> points)
    {
        var segments = new Segment[points.Count - 1];
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = new Segment(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y);
        }

        return segments;
    }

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
