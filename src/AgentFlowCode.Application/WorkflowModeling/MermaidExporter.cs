namespace AgentFlowCode.Application.WorkflowModeling;

using System.Text;
using AgentFlowCode.Domain;

/// <summary>
/// Renders a <see cref="WorkflowGraph"/> as a Mermaid flowchart, colouring
/// nodes by their current <see cref="Domain.NodeRunState"/>. Regenerating the
/// chart whenever a status changes is how the UI reflects live progress.
/// </summary>
public static class MermaidExporter
{
    public static string Export(
        WorkflowGraph graph,
        IReadOnlyDictionary<string, NodeRunState>? nodeStates = null,
        string? activeNodeId = null)
    {
        var sb = new StringBuilder("flowchart TD\n");

        // Status styling: semantic colours per docs/styleguide.md; the active
        // node is highlighted with the accent.
        sb.AppendLine("  classDef pending stroke:#6e7681,color:#e8e8ea,fill:#1a1a1f,stroke-width:1px;");
        sb.AppendLine("  classDef running stroke:#58a6ff,color:#e8e8ea,fill:#1a1a1f,stroke-width:2px;");
        sb.AppendLine("  classDef waiting stroke:#d29922,color:#e8e8ea,fill:#1a1a1f,stroke-width:2px;");
        sb.AppendLine("  classDef completed stroke:#3fb950,color:#e8e8ea,fill:#1a1a1f,stroke-width:1px;");
        sb.AppendLine("  classDef failed stroke:#f85149,color:#e8e8ea,fill:#1a1a1f,stroke-width:2px;");
        sb.AppendLine("  classDef active stroke:#c6f04a,color:#e8e8ea,fill:#1a1a1f,stroke-width:2.5px;");

        foreach (var node in graph.Nodes)
        {
            // A question node is marked "(?)"; a free-text question
            // (ADR 0024) additionally "(✎)".
            var label = node.HasQuestion ? $"{node.Title} {NodeQuestionMarker(node)}" : node.Title;
            var escaped = Escape(label);
            sb.AppendLine($"  {MermaidId(node.Id)}[\"{escaped}\"];");
        }

        foreach (var edge in graph.Edges)
        {
            var arrow = edge.IsLoop ? $"-. |{Escape(edge.Label ?? "loop")}| .->" : "-->";
            sb.AppendLine($"  {MermaidId(edge.From)} {arrow} {MermaidId(edge.To)};");
        }

        foreach (var node in graph.Nodes)
        {
            var state = nodeStates?.GetValueOrDefault(node.Id);
            var className = node.Id == activeNodeId
                ? "active"
                : state switch
                {
                    NodeRunState.Running => "running",
                    NodeRunState.WaitingForUser => "waiting",
                    NodeRunState.Completed => "completed",
                    NodeRunState.Failed => "failed",
                    _ => "pending",
                };

            sb.AppendLine($"  {MermaidId(node.Id)}:::{className};");
        }

        return sb.ToString();
    }

    private static string MermaidId(string id) => "n_" + id.Replace("-", "_").Replace("#", "_");

    private static string NodeQuestionMarker(WorkflowGraphNode node) =>
        node.IsFreeTextQuestion ? "(?✎)" : "(?)";

    private static string Escape(string text) =>
        text.Replace("\"", "&quot;").Replace("\n", " ");
}
