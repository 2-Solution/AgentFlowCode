namespace AgentFlowCode.Web.Services;

using System.Text;
using System.Web;
using AgentFlowCode.Api.Contracts;

/// <summary>
/// Renders a <see cref="GraphDto"/> as a static SVG flowchart. Server-side
/// and dependency-free (issue #2): the graphical view no longer needs
/// Mermaid or a CDN script — the SVG ships with the response and the node
/// status colors come from the styleguide tokens via CSS classes.
/// </summary>
public static class GraphSvgExporter
{
    private const int NodeWidth = 180;
    private const int NodeHeight = 64;
    private const int ColumnGap = 260;
    private const int RowGap = 120;
    private const int PerRow = 3;
    private const int Margin = 20;

    public static string Export(GraphDto graph, string? activeNodeId = null)
    {
        var markerId = $"graph-arrow-{Guid.NewGuid():N}";
        var width = Margin + (Math.Min(graph.Nodes.Count, PerRow) - 1) * ColumnGap + NodeWidth + Margin;
        var rows = Math.Max(1, (graph.Nodes.Count + PerRow - 1) / PerRow);
        var height = Margin + (rows - 1) * RowGap + NodeHeight + Margin;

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
            if (edge.IsLoop)
            {
                sb.Append("<path class=\"graph-edge graph-edge-loop\" d=\"").Append(LoopPath(graph, edge))
                    .Append("\" marker-end=\"url(#").Append(markerId).Append("-loop)\"/>");
                var (labelX, labelY) = LoopLabelPosition(graph, edge);
                sb.Append("<text class=\"graph-edge-label\" x=\"").Append(labelX).Append("\" y=\"").Append(labelY)
                    .Append("\">").Append(Escape(edge.Label ?? "loop")).Append("</text>");
            }
            else
            {
                var (x1, y1, x2, y2) = EdgePoints(graph.Nodes, edge.From, edge.To);
                sb.Append("<line class=\"graph-edge\" x1=\"").Append(x1).Append("\" y1=\"").Append(y1)
                    .Append("\" x2=\"").Append(x2).Append("\" y2=\"").Append(y2)
                    .Append("\" marker-end=\"url(#").Append(markerId).Append(")\"/>");
            }
        }

        foreach (var node in graph.Nodes)
        {
            var (left, top) = Position(graph.Nodes, node.Id);
            var isActive = node.Id == activeNodeId;
            sb.Append("<g class=\"graph-node state-").Append(node.State.ToLowerInvariant())
                .Append(isActive ? " is-active" : string.Empty)
                .Append("\" transform=\"translate(").Append(left).Append(',').Append(top).Append(")\">");
            sb.Append("<rect width=\"").Append(NodeWidth).Append("\" height=\"").Append(NodeHeight).Append("\" rx=\"8\"/>");
            sb.Append("<text class=\"graph-node-title\" x=\"12\" y=\"24\">")
                .Append(Escape(node.Title + (node.HasQuestion ? " (?)" : string.Empty))).Append("</text>");
            sb.Append("<text class=\"graph-node-meta\" x=\"12\" y=\"44\">")
                .Append("<tspan class=\"mono\">").Append(Escape(node.AgentName)).Append("</tspan> / ")
                .Append(Escape(node.Role)).Append("</text>");
            sb.Append("</g>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static (int Left, int Top) Position(IReadOnlyList<GraphNodeDto> nodes, string nodeId)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Id == nodeId)
            {
                return (Margin + (i % PerRow) * ColumnGap, Margin + (i / PerRow) * RowGap);
            }
        }

        return (0, 0);
    }

    private static (int X1, int Y1, int X2, int Y2) EdgePoints(
        IReadOnlyList<GraphNodeDto> nodes, string fromId, string toId)
    {
        var from = Position(nodes, fromId);
        var to = Position(nodes, toId);
        return (from.Left + NodeWidth, from.Top + NodeHeight / 2, to.Left, to.Top + NodeHeight / 2);
    }

    private static string LoopPath(GraphDto graph, GraphEdgeDto edge)
    {
        var nodes = graph.Nodes;
        var from = Position(nodes, edge.From);
        var to = Position(nodes, edge.To);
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

    private static (int X, int Y) LoopLabelPosition(GraphDto graph, GraphEdgeDto edge)
    {
        var from = Position(graph.Nodes, edge.From);
        var to = Position(graph.Nodes, edge.To);
        var x = edge.From == edge.To ? from.Left + NodeWidth / 2 - 40 : (from.Left + to.Left) / 2 - 40;
        return (x, Math.Min(from.Top, to.Top) - 34);
    }

    private static string Escape(string text) => HttpUtility.HtmlEncode(text);
}
