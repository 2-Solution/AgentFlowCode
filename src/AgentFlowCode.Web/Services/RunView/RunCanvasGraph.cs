using AgentFlowCode.Api.Contracts;

namespace AgentFlowCode.Web.Services.RunView;

/// <summary>An edge of the run canvas.</summary>
public sealed record RunEdge(string From, string To, string? Label, bool IsLoop)
{
    public string Key => $"{this.From}->{this.To}{(this.IsLoop ? "#loop" : string.Empty)}";
}

/// <summary>
/// The graph as the run canvas draws it: a parallel fork is no card of its
/// own, its predecessor connects to every branch head directly.
/// </summary>
public static class RunCanvasGraph
{
    private const double ColumnPitch = 366;
    private const double RowPitch = 324;
    private const double Margin = 24;

    // Positions of AgentFlow's default workflow (workflow/layout.ts), see NOTICE.
    // The orchestrator runs before the implementer here, so it has its own
    // column and everything after it moves one column on.
    private static readonly Dictionary<string, (double X, double Y)> DefaultWorkflow = new(StringComparer.OrdinalIgnoreCase)
    {
        ["architect"] = (22.7, 322.9),
        ["requirements-approval"] = (384.3, 524.0),
        ["orchestrator"] = (746.0, 322.9),
        ["implementer"] = (1107.1, 301.3),
        ["code-review"] = (1473.3, 131.1),
        ["security-review"] = (1477.2, 454.7),
        ["consolidate"] = (1850.1, 345.7),
        ["final-architect"] = (2211.8, 445.8),
        ["ready-for-pr"] = (2521.5, 377.4),
    };

    public static IReadOnlyList<GraphNodeDto> Nodes(GraphDto graph) => [.. graph.Nodes.Where(n => !n.IsParallel)];

    public static IReadOnlyList<RunEdge> Edges(GraphDto graph)
    {
        var forks = graph.Nodes.Where(n => n.IsParallel).Select(n => n.Id).ToHashSet();
        var result = new List<RunEdge>();
        foreach (var edge in graph.Edges)
        {
            if (forks.Contains(edge.From))
            {
                continue;
            }

            foreach (var target in Targets(edge.To, forks, graph, []))
            {
                var mapped = new RunEdge(edge.From, target, edge.Label, edge.IsLoop);
                if (!result.Any(e => e.Key == mapped.Key))
                {
                    result.Add(mapped);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Card positions: AgentFlow's own arrangement for its default workflow,
    /// otherwise columns by rank, each centered on the tallest one.
    /// </summary>
    public static IReadOnlyDictionary<string, (double X, double Y)> Positions(GraphDto graph)
    {
        var nodes = Nodes(graph);
        if (nodes.Count > 1 && nodes.All(n => DefaultWorkflow.ContainsKey(n.Id)))
        {
            return nodes.ToDictionary(n => n.Id, n => DefaultWorkflow[n.Id]);
        }

        var ranks = GraphLayout.Compute(new GraphLayout.Input(
            [.. nodes.Select(n => n.Id)],
            [.. Edges(graph).Select(e => (e.From, e.To, e.IsLoop))])).Ranks;
        var columns = nodes.GroupBy(n => GraphLayout.RankOf(ranks, n.Id)).ToList();
        var rows = columns.Count == 0 ? 0 : columns.Max(c => c.Count());
        var result = new Dictionary<string, (double X, double Y)>();
        foreach (var column in columns)
        {
            var row = (rows - column.Count()) / 2.0;
            foreach (var node in column)
            {
                result[node.Id] = (Margin + (column.Key * ColumnPitch), Margin + (row++ * RowPitch));
            }
        }

        return result;
    }

    /// <summary>
    /// The cards that need attention, highest priority first: waiting for a
    /// person, failed, running; otherwise the last completed, else the first.
    /// </summary>
    public static IReadOnlyList<string> Focus(IReadOnlyList<RunCard> cards)
    {
        foreach (var tier in new Func<RunCard, bool>[]
        {
            c => RunCardState.IsWaiting(c.State),
            c => c.State == RunCardState.Failed,
            c => c.State == RunCardState.Running,
        })
        {
            var hits = cards.Where(tier).Select(c => c.Id).ToList();
            if (hits.Count > 0)
            {
                return hits;
            }
        }

        var last = cards.LastOrDefault(c => c.State == RunCardState.Completed) ?? cards.FirstOrDefault();
        return last is null ? [] : [last.Id];
    }

    private static IEnumerable<string> Targets(string to, HashSet<string> forks, GraphDto graph, HashSet<string> seen)
    {
        if (!forks.Contains(to))
        {
            return [to];
        }

        return seen.Add(to)
            ? graph.Edges.Where(e => e.From == to).SelectMany(e => Targets(e.To, forks, graph, seen))
            : [];
    }
}
