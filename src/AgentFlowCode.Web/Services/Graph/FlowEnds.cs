namespace AgentFlowCode.Web.Services.Graph;

using AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Start and end of a workflow as round nodes of the chart (ADR 0065). They are
/// drawn, not kept: what starts a workflow stands in its trigger, where it ends
/// follows from the steps. No id of a step begins with "@".
/// </summary>
public static class FlowEnds
{
    public const string Start = "@start";
    public const string End = "@end";

    public static bool Is(string? id) => id is ['@', ..];

    /// <summary>The event a start node stands for; null for the one of a person.</summary>
    public static int? EventOf(string id) => id.StartsWith(Start, StringComparison.Ordinal) && int.TryParse(id[Start.Length..], out var at) ? at : null;

    public static IReadOnlyList<string> Ids(WorkflowSpec spec) =>
        spec.Nodes.Count == 0 ? [] : [Start, .. spec.Events.Select((_, i) => $"{Start}{i}"), End];

    public static IReadOnlyList<CanvasEdge> Edges(WorkflowSpec spec, IReadOnlyList<string> steps, IReadOnlyList<WorkflowEdgeSpec> edges)
    {
        if (spec.Nodes.Count == 0)
        {
            return [];
        }

        static CanvasEdge Edge(string from, string to) => new(from, to, false, null, ClearOnClick: false, Key: $"{from}>{to}");
        var goesOn = edges.Where(e => !e.IsLoop).Select(e => e.From).ToHashSet();
        var ends = steps.Where(id => !goesOn.Contains(id)
            || (spec.Nodes.FirstOrDefault(n => n.Id == id) is { } node && (FlowLinks.IsEnd(node.Flow.Next) || node.Flow.Cases.Any(c => FlowLinks.IsEnd(c.To)))));
        return [.. Ids(spec).Where(i => i != End).Select(i => Edge(i, spec.Nodes[0].Id)), .. ends.Select(i => Edge(i, End))];
    }

    /// <returns>Name and filter.</returns>
    public static (string Title, string Only) Text(WorkflowSpec spec, string id) =>
        id == End ? (L.T("End"), string.Empty)
        : EventOf(id) is { } at && at < spec.Events.Count ? (spec.Events[at].Title, spec.Events[at].Only)
        : (spec.TriggerKind == WorkflowSpec.OnBacklog ? L.T("Chosen tickets") : L.T("By hand"), string.Empty);
}
