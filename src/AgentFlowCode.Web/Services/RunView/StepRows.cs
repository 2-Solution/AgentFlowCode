namespace AgentFlowCode.Web.Services.RunView;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.WorkflowModeling;

/// <summary>A row of the table of steps (issue #93).</summary>
/// <param name="IsTogether">True for a step of a parallel block.</param>
/// <param name="Next">The steps that come after it, with the condition if there is one.</param>
/// <param name="Back">The steps it can send the work back to.</param>
public sealed record StepRow(
    string Id, string Title, RunCardKind Kind, string Harness, bool IsTogether,
    IReadOnlyList<string> Before, IReadOnlyList<string> Next, IReadOnlyList<string> Back);

/// <summary>The steps of a workflow as rows, in the order in which they are written. The same rule for run, designer and preview.</summary>
public static class StepRows
{
    public static IReadOnlyList<StepRow> Of(GraphDto graph)
    {
        var forks = graph.Nodes.Where(n => n.IsParallel).Select(n => n.Id).ToHashSet();
        var together = forks.SelectMany(f => Members(graph, f)).ToHashSet();
        return Connect(
            [.. RunCanvasGraph.Nodes(graph).Select(n => (n.Id, n.Title, RunCardMapper.KindOf(n), n.Harness, together.Contains(n.Id)))],
            RunCanvasGraph.Edges(graph));
    }

    public static IReadOnlyList<StepRow> Of(WorkflowSpec spec)
    {
        var rows = new List<(string, string, RunCardKind, string, bool)>();
        foreach (var node in spec.Nodes)
        {
            rows.Add((node.Id, node.Title, StepActors.Of(node), node.Harness, false));
            rows.AddRange((node.Branches ?? []).SelectMany(b => b).Select(b => (b.Id, b.Title, StepActors.Of(b), b.Harness, true)));
        }

        return Connect(rows, [.. spec.Edges.Select(e => new RunEdge(e.From, e.To, e.Label, e.IsLoop))]);
    }

    /// <summary>The steps of a parallel block: what one branch reaches and not all of them, because there they have met again.</summary>
    private static IEnumerable<string> Members(GraphDto graph, string fork)
    {
        var next = graph.Edges.Where(e => !e.IsLoop).ToLookup(e => e.From, e => e.To);
        var branches = next[fork].Select(head =>
        {
            var reached = new HashSet<string>();
            var open = new Stack<string>([head]);
            while (open.TryPop(out var id))
            {
                if (reached.Add(id))
                {
                    foreach (var to in next[id]) { open.Push(to); }
                }
            }

            return reached;
        }).ToList();
        return branches.Count < 2 ? next[fork] : branches.SelectMany(b => b).Where(id => !branches.All(b => b.Contains(id)));
    }

    private static IReadOnlyList<StepRow> Connect(
        IReadOnlyList<(string Id, string Title, RunCardKind Kind, string Harness, bool IsTogether)> steps, IReadOnlyList<RunEdge> edges)
    {
        string Name(string id) => steps.FirstOrDefault(s => s.Id == id).Title ?? id;
        string Way(RunEdge edge) => string.IsNullOrWhiteSpace(edge.Label) ? Name(edge.To) : $"{Name(edge.To)} ({edge.Label})";
        return [.. steps.Select(s => new StepRow(
            s.Id, s.Title, s.Kind, s.Harness, s.IsTogether,
            [.. edges.Where(e => e.To == s.Id && !e.IsLoop).Select(e => e.From).Distinct()],
            [.. edges.Where(e => e.From == s.Id && !e.IsLoop).Select(Way).Distinct()],
            [.. edges.Where(e => e.From == s.Id && e.IsLoop).Select(Way).Distinct()]))];
    }
}
