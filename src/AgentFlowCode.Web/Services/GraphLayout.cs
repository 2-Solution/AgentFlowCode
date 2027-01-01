namespace AgentFlowCode.Web.Services;

/// <summary>
/// Shared layered graph layout (ADR 0025): the one layout both the
/// server-rendered SVG export (ADR 0022) and the interactive canvases —
/// the run canvas and the editor canvas — consume, so every view of a
/// workflow shows the same geometry.
///
/// The layout grows left-to-right without wrapping: every longest-path
/// layer becomes one column, a long sequential chain simply extends to the
/// right (pan/zoom keeps it reachable). Parallel branches of one fork
/// stack top-to-bottom inside their column. Ranks come from a longest-path
/// layering over the acyclic edge set (declared loop edges and DFS back
/// edges excluded), column members keep discovery order so the result is
/// deterministic, and loop arcs get their headroom above the top row.
/// </summary>
public static class GraphLayout
{
    public const int NodeWidth = 180;
    public const int NodeHeight = 74;
    public const int ColumnGap = 260;
    public const int RowGap = 120;
    public const int Margin = 20;

    /// <summary>Minimal layout input: node ids plus edges; loops flagged.</summary>
    public sealed record Input(
        IReadOnlyList<string> Nodes,
        IReadOnlyList<(string From, string To, bool IsLoop)> Edges);

    public sealed record Result(
        IReadOnlyDictionary<string, (int Left, int Top)> Positions,
        IReadOnlyDictionary<string, int> Ranks,
        int Width,
        int Height);

    public static Result Compute(Input input)
    {
        var ranks = Ranks(input);
        var positions = Layout(input, ranks, out var width, out var height);

        // Loop and back edges arc over the top of the graph. When nodes
        // stand in the arc's way the lift needs room above the topmost
        // row: shift the whole canvas down by the required headroom so the
        // arcs stay inside the canvas and clear of every box.
        var headroom = LoopHeadroom(input, ranks, positions);
        if (headroom > 0)
        {
            foreach (var id in positions.Keys.ToList())
            {
                var (left, top) = positions[id];
                positions[id] = (left, top + headroom);
            }

            height += headroom;
        }

        return new Result(positions, ranks, width, height);
    }

    /// <summary>Convenience overload for the API graph DTO.</summary>
    public static Result Compute(IReadOnlyList<string> nodes, IReadOnlyList<(string From, string To, bool IsLoop)> edges) =>
        Compute(new Input(nodes, edges));

    /// <summary>
    /// Layers become columns left to right; within a column nodes stack
    /// top to bottom and the column is centered vertically, so a fork's
    /// branch heads sit side by side and the fan-in successor sits centered
    /// after them.
    /// </summary>
    private static Dictionary<string, (int Left, int Top)> Layout(
        Input input, Dictionary<string, int> ranks, out int width, out int height)
    {
        var layerOf = new SortedDictionary<int, List<string>>();
        foreach (var node in input.Nodes)
        {
            var rank = ranks.TryGetValue(node, out var r) ? r : 0;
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
                positions[layer[i]] = (Margin + rank * ColumnGap, Margin + offset + i * RowGap);
            }
        }

        return positions;
    }

    /// <summary>Longest-path rank per node over the acyclic edge set.</summary>
    private static Dictionary<string, int> Ranks(Input input)
    {
        var successors = SuccessorsWithoutBackEdges(input);
        var indegree = input.Nodes.ToDictionary(n => n, _ => 0);
        foreach (var edges in successors.Values)
        {
            foreach (var to in edges)
            {
                indegree[to]++;
            }
        }

        var ranks = new Dictionary<string, int>();
        var queue = new List<string>();
        foreach (var node in input.Nodes)
        {
            if (indegree[node] == 0)
            {
                ranks[node] = 0;
                queue.Add(node);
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
        foreach (var node in input.Nodes)
        {
            ranks.TryAdd(node, 0);
        }

        return ranks;
    }

    /// <summary>
    /// Successor lists without the edges that close a cycle: declared loop
    /// edges and, found by a gray/black DFS in insertion order, any edge
    /// back to a node on the current path. The remainder is a DAG.
    /// </summary>
    private static Dictionary<string, List<string>> SuccessorsWithoutBackEdges(Input input)
    {
        var all = input.Nodes.ToDictionary(n => n, _ => new List<string>());
        foreach (var (from, to, isLoop) in input.Edges)
        {
            if (!isLoop && from != to && all.ContainsKey(from) && all.ContainsKey(to))
            {
                all[from].Add(to);
            }
        }

        const int White = 0, Gray = 1, Black = 2;
        var color = input.Nodes.ToDictionary(n => n, _ => White);
        var backEdges = new HashSet<(string From, string To)>();

        foreach (var root in input.Nodes)
        {
            if (color[root] != White)
            {
                continue;
            }

            var stack = new Stack<(string Node, IEnumerator<string> Edges)>();
            color[root] = Gray;
            stack.Push((root, all[root].GetEnumerator()));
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

    /// <summary>
    /// Extra space above the topmost row that the loop/back-edge arcs need
    /// to stay clear of the node boxes and the canvas top: the smallest
    /// arc control height over all loop edges, lifted (unbounded, the
    /// canvas grows) until every arc is clear.
    /// </summary>
    private static int LoopHeadroom(
        Input input, Dictionary<string, int> ranks, Dictionary<string, (int Left, int Top)> positions)
    {
        var minControl = 12;
        foreach (var (from, to, isLoop) in input.Edges)
        {
            if (!isLoop && RankOf(ranks, to) > RankOf(ranks, from))
            {
                continue;
            }

            var fromPos = positions.GetValueOrDefault(from);
            var toPos = positions.GetValueOrDefault(to);
            var x1 = fromPos.Left + NodeWidth / 2;
            var y1 = fromPos.Top;
            var x2 = toPos.Left + NodeWidth / 2;
            var y2 = toPos.Top;
            if (from == to)
            {
                // Self-loop: fixed arc 40 above the node's top edge.
                minControl = Math.Min(minControl, y1 - 40);
                continue;
            }

            var control = Math.Min(y1, y2) - 36;
            var boxes = NodeBoxes(input, positions, from, to);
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

    public static int RankOf(IReadOnlyDictionary<string, int> ranks, string nodeId) =>
        ranks.GetValueOrDefault(nodeId);

    // ------------------------------------------------------------------
    // Geometry helpers shared with the exporter (loop headroom clearance).
    // ------------------------------------------------------------------

    public sealed record Segment(double X1, double Y1, double X2, double Y2);

    public sealed record Box(double Left, double Top, double Right, double Bottom);

    /// <summary>Node boxes of the whole layout except the given endpoints.</summary>
    private static List<Box> NodeBoxes(
        Input input,
        Dictionary<string, (int Left, int Top)> positions,
        params string[] exclude)
    {
        var excluded = new HashSet<string>(exclude);
        var boxes = new List<Box>();
        foreach (var node in input.Nodes)
        {
            if (excluded.Contains(node) || !positions.TryGetValue(node, out var p))
            {
                continue;
            }

            boxes.Add(new Box(p.Left, p.Top, p.Left + NodeWidth, p.Top + NodeHeight));
        }

        return boxes;
    }

    public static Box Inflate(Box box, double margin) =>
        new(box.Left - margin, box.Top - margin, box.Right + margin, box.Bottom + margin);

    /// <summary>True when no segment of the polyline enters an inflated node box.</summary>
    public static bool Clear(Segment[] segments, List<Box> boxes)
    {
        foreach (var segment in segments)
        {
            foreach (var box in boxes)
            {
                if (SegmentHitsBox(segment, Inflate(box, 6 /* HitMargin */)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Liang-Barsky segment/box intersection.</summary>
    public static bool SegmentHitsBox(Segment s, Box b)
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

    /// <summary>Points along the cubic bezier, endpoints included.</summary>
    public static List<(double X, double Y)> CurvePoints(
        (double X, double Y) p0, (double X, double Y) c1, (double X, double Y) c2, (double X, double Y) p3)
    {
        const int CurveSamples = 24;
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

    public static Segment[] SampleSegments(List<(double X, double Y)> points)
    {
        var segments = new Segment[points.Count - 1];
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = new Segment(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y);
        }

        return segments;
    }
}
