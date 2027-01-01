using AgentFlowCode.Application.WorkflowModeling;

namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// Maps the editor's structured workflow spec to canvas cards (ADR 0027):
/// no run state exists there, so every card is pending; fork nodes carry
/// the branch count, question loops a "loop → target" line. Pure functions —
/// unit-tested without Blazor.
/// </summary>
public static class WorkflowCanvasMapper
{
    /// <summary>
    /// The card for one spec node (top-level or parallel-branch member).
    /// </summary>
    public static NodeCard CardOf(WorkflowNodeSpec node)
    {
        var meta = new List<string>();
        if (node.Branches is { } branches)
        {
            meta.Add($"parallel fork - {branches.Count} branches");
        }
        else
        {
            meta.Add($"{node.AgentName} / {node.Role}");
        }

        if (node.Question?.LoopTarget is { Length: > 0 } loopTarget)
        {
            meta.Add($"loop → {loopTarget}");
        }

        return new NodeCard(
            Title: node.Title,
            State: NodeStateVisuals.Pending,
            IsFork: node.Branches is not null,
            QuestionText: node.Question is null ? null : "asks",
            Meta: meta,
            Output: null,
            Error: null);
    }

    /// <summary>
    /// The card for one spec node on the editor canvas. Identical to
    /// <see cref="CardOf"/>: the loop's target is carried by the card
    /// (a meta line "loop → target") and the canvas reads it from the spec,
    /// the remove button from <see cref="CanvasNodeModel.Removable"/>.
    /// </summary>
    /// <param name="node">The spec node.</param>
    /// <param name="removable">True for top-level spec nodes (accepted for call-site clarity).</param>
    public static NodeCard EditorCardOf(WorkflowNodeSpec node, bool removable) => CardOf(node);

    /// <summary>
    /// Every node the canvas must draw: the spec's top-level nodes plus the
    /// parallel-branch members (referenced by edges but not top-level nodes)
    /// and every edge endpoint, so no edge points at an invisible node.
    /// </summary>
    public static IReadOnlyList<string> NodeIdsOf(WorkflowSpec spec, IReadOnlyList<WorkflowEdgeSpec> edges)
    {
        var ids = spec.Nodes.Select(n => n.Id).ToList();
        foreach (var member in BranchMembers(spec))
        {
            if (!ids.Contains(member.Id))
            {
                ids.Add(member.Id);
            }
        }

        foreach (var edge in edges)
        {
            if (!ids.Contains(edge.From))
            {
                ids.Add(edge.From);
            }

            if (!ids.Contains(edge.To))
            {
                ids.Add(edge.To);
            }
        }

        return ids;
    }

    /// <summary>
    /// The spec's edges as canvas edges: loop edges are clickable (they
    /// carry the remove action), forward edges are not.
    /// </summary>
    public static IReadOnlyList<CanvasEdge> EdgesOf(IReadOnlyList<WorkflowEdgeSpec> edges) =>
        [.. edges.Select(e => new CanvasEdge(e.From, e.To, e.IsLoop, e.Label, ClearOnClick: e.IsLoop))];

    /// <summary>Parallel-branch members of every fork node, in declaration order.</summary>
    public static IReadOnlyList<WorkflowNodeSpec> BranchMembers(WorkflowSpec spec) =>
        [
            .. spec.Nodes
                .Where(n => n.Branches is not null)
                .SelectMany(n => n.Branches!)
                .SelectMany(branch => branch),
        ];

    /// <summary>
    /// The first node of every declared loop edge: the card of that node
    /// offers to remove the loop (its id is the loop edge's source).
    /// </summary>
    public static IReadOnlyDictionary<string, string> LoopSourcesByTarget(IReadOnlyList<WorkflowEdgeSpec> edges) =>
        edges.Where(e => e.IsLoop).GroupBy(e => e.To).ToDictionary(g => g.Key, g => g.First().From);
}