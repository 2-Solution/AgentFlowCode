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
            meta.Add(L.T("parallel fork - {0} branches", branches.Count));
        }
        else if (node.IsDecision)
        {
            meta.Add(L.N(node.Flow.Cases.Count, "{0} case, else", "{0} cases, else"));
        }
        else
        {
            meta.Add($"{node.System?.Uses ?? node.AgentName} / {node.Role}");
        }

        if (node.Question?.LoopTarget is { Length: > 0 } loopTarget)
        {
            meta.Add(L.T("loop → {0}", loopTarget));
        }

        // Where a run can end is no edge, so the card says it.
        if (FlowLinks.IsEnd(node.Flow.Next) || node.Flow.Cases.Any(c => FlowLinks.IsEnd(c.To)))
        {
            meta.Add(L.T("run can end here"));
        }

        return new NodeCard(
            Title: node.Title,
            State: NodeStateVisuals.Pending,
            IsFork: node.Branches is not null,
            QuestionText: node.Question is null ? null : L.T("asks"),
            Meta: meta,
            Output: null,
            Error: null) { Actor = RunView.StepActors.Of(node) };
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
    /// The spec's edges as canvas edges. All can be chosen by a click but
    /// those inside a parallel block, which go with their steps.
    /// </summary>
    public static IReadOnlyList<CanvasEdge> EdgesOf(IReadOnlyList<WorkflowEdgeSpec> edges) =>
        [.. edges.Select(e => new CanvasEdge(e.From, e.To, e.IsLoop, e.Label, ClearOnClick: e.Kind != WorkflowEdgeKind.Branch, Key: KeyOf(e)))];

    public static string KeyOf(WorkflowEdgeSpec edge) => CanvasDiagramFactory.EdgeKey(edge.From, edge.To, edge.IsLoop)
        + (edge.Kind is WorkflowEdgeKind.Case or WorkflowEdgeKind.Failure or WorkflowEdgeKind.GiveUp ? $"#{edge.Kind}{edge.CaseIndex}" : string.Empty);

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