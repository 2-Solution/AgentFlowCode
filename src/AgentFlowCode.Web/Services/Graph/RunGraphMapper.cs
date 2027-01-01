using AgentFlowCode.Api.Contracts;

namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// Maps a run graph DTO plus node runs to the cards and edge classification
/// the canvas draws (ADR 0027): the node-run record wins over the graph
/// node state when present (it carries the loop iteration), unknown states
/// fall back to pending, and live edges are the ones whose source is done
/// while the run itself is still active. Pure functions — unit-tested
/// without Blazor; the mapping replaces the inline one the ADR 0025
/// canvas applied in its markup.
/// </summary>
public static class RunGraphMapper
{
    /// <summary>Run states during which the canvas animates (live canvas, ADR 0025).</summary>
    public static bool IsLiveRun(string? runState) =>
        runState is "Running" or "WaitingForUser" or "Paused";

    /// <summary>The card for one graph node, given the runs recorded for it.</summary>
    public static NodeCard CardOf(GraphNodeDto node, IReadOnlyList<NodeRunDto>? runs)
    {
        var last = LastRun(runs);
        var meta = new List<string> { $"{node.AgentName} / {node.Role} / {node.Harness}" };
        if (last is not null)
        {
            meta.Add($"iteration {last.Iteration + 1}");
        }

        return new NodeCard(
            Title: node.Title,
            State: StateOf(node, runs),
            IsFork: node.IsParallel,
            QuestionText: node.HasQuestion ? (node.IsFreeTextQuestion ? "asks free text" : "asks") : null,
            Meta: meta,
            Output: last?.Output,
            Error: last?.ErrorMessage);
    }

    /// <summary>
    /// The state a node shows: the latest node-run record wins when present,
    /// otherwise the graph node state; unknown falls back to pending.
    /// </summary>
    public static string StateOf(GraphNodeDto node, IReadOnlyList<NodeRunDto>? runs)
    {
        if (LastRun(runs) is { } run)
        {
            return NodeStateVisuals.Normalize(run.State);
        }

        return NodeStateVisuals.Normalize(node.State);
    }

    /// <summary>
    /// Groups node runs by node id (the run canvas folds them into the nodes).
    /// </summary>
    public static IReadOnlyDictionary<string, List<NodeRunDto>> RunsByNode(IReadOnlyList<NodeRunDto>? runs)
    {
        var result = new Dictionary<string, List<NodeRunDto>>();
        if (runs is not null)
        {
            foreach (var run in runs)
            {
                if (!result.TryGetValue(run.NodeId, out var list))
                {
                    result[run.NodeId] = list = [];
                }

                list.Add(run);
            }
        }

        return result;
    }

    /// <summary>
    /// Whether a graph edge is a loop: declared as one, or pointing back a
    /// rank in the layout (a DFS back edge).
    /// </summary>
    public static bool IsLoopEdge(GraphEdgeDto edge, GraphLayout.Result layout) =>
        edge.IsLoop || GraphLayout.RankOf(layout.Ranks, edge.To) < GraphLayout.RankOf(layout.Ranks, edge.From);

    /// <summary>
    /// Whether an edge currently carries visible flow: the run is live and
    /// its source node is completed or running.
    /// </summary>
    public static bool IsLiveEdge(
        GraphEdgeDto edge,
        IReadOnlyList<GraphNodeDto> nodes,
        IReadOnlyDictionary<string, List<NodeRunDto>> runsByNode,
        string? runState)
    {
        if (!IsLiveRun(runState))
        {
            return false;
        }

        var node = nodes.FirstOrDefault(n => n.Id == edge.From);
        return node is not null && NodeStateVisuals.IsLiveEdgeSource(StateOf(node, RunsOf(runsByNode, edge.From)));
    }

    /// <summary>
    /// The graph's edges classified for the canvas: loop edges (declared or
    /// back edge in the layout) and live edges (source done, run active).
    /// </summary>
    public static IReadOnlyList<CanvasEdge> EdgesOf(
        GraphDto graph,
        GraphLayout.Result layout,
        IReadOnlyDictionary<string, List<NodeRunDto>> runsByNode,
        string? runState) =>
        [
            .. graph.Edges.Select(edge => new CanvasEdge(
                edge.From,
                edge.To,
                IsLoopEdge(edge, layout),
                edge.Label,
                Live: IsLiveEdge(edge, graph.Nodes, runsByNode, runState))),
        ];

    private static IReadOnlyList<NodeRunDto>? RunsOf(IReadOnlyDictionary<string, List<NodeRunDto>> runsByNode, string nodeId) =>
        runsByNode.TryGetValue(nodeId, out var runs) ? runs : null;

    private static NodeRunDto? LastRun(IReadOnlyList<NodeRunDto>? runs) =>
        runs is { Count: > 0 } ? runs[^1] : null;
}