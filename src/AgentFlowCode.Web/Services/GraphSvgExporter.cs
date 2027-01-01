namespace AgentFlowCode.Web.Services;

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
/// </summary>
public static class GraphSvgExporter
{
    private const int NodeWidth = 180;
    private const int NodeHeight = 64;
    private const int ColumnGap = 260;
    private const int RowGap = 120;
    private const int Margin = 20;

    public static string Export(GraphDto graph, string? activeNodeId = null)
    {
        var ranks = Ranks(graph);
        var positions = Layout(graph, ranks, out var width, out var height);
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

        foreach (var edge in graph.Edges)
        {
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
                var (x1, y1, x2, y2) = EdgePoints(positions, edge.From, edge.To);
                sb.Append("<line class=\"graph-edge\" x1=\"").Append(x1).Append("\" y1=\"").Append(y1)
                    .Append("\" x2=\"").Append(x2).Append("\" y2=\"").Append(y2)
                    .Append("\" marker-end=\"url(#").Append(markerId).Append(")\"/>");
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
                .Append(Escape(node.Title + ForkMarker(node) + (node.HasQuestion ? " (?)" : string.Empty))).Append("</text>");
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

    private static (int X1, int Y1, int X2, int Y2) EdgePoints(
        Dictionary<string, (int Left, int Top)> positions, string fromId, string toId)
    {
        var from = positions.GetValueOrDefault(fromId);
        var to = positions.GetValueOrDefault(toId);
        return (from.Left + NodeWidth, from.Top + NodeHeight / 2, to.Left, to.Top + NodeHeight / 2);
    }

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

        var midY = Math.Min(y1, y2) - 36;
        return $"M{x1},{y1} C{x1},{midY} {x2},{midY} {x2},{y2}";
    }

    private static (int X, int Y) LoopLabelPosition(
        GraphDto graph, GraphEdgeDto edge, Dictionary<string, (int Left, int Top)> positions)
    {
        var from = positions.GetValueOrDefault(edge.From);
        var to = positions.GetValueOrDefault(edge.To);
        var x = edge.From == edge.To ? from.Left + NodeWidth / 2 - 40 : (from.Left + to.Left) / 2 - 40;
        return (x, Math.Min(from.Top, to.Top) - 34);
    }

    private static string Escape(string text) => HttpUtility.HtmlEncode(text);
}
