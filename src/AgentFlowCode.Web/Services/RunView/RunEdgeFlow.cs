namespace AgentFlowCode.Web.Services.RunView;

/// <summary>A capsule that runs along an edge when work is handed to the next step.</summary>
public sealed record Baton(string Key, string Text, bool IsLoop);

/// <summary>
/// Which edges carry work (rules of AgentFlow's workflow/batons.ts): an edge
/// flows while its source is done and its target is live.
/// </summary>
public static class RunEdgeFlow
{
    public static bool Flows(RunEdge edge, IReadOnlyList<RunEdge> edges, IReadOnlyDictionary<string, string> states)
    {
        if (!IsState(states, edge.From, RunCardState.Completed) || !RunCardState.IsLive(states.GetValueOrDefault(edge.To)))
        {
            return false;
        }

        // Once a loop has fired it is the loop edge that feeds the target;
        // the forward source stays completed and must not count again.
        return edge.IsLoop || !edges.Any(e => e.IsLoop && e.To == edge.To && IsState(states, e.From, RunCardState.Completed));
    }

    /// <summary>Whether the edge was used: its source is done and its target was reached.</summary>
    public static bool IsDone(RunEdge edge, IReadOnlyDictionary<string, string> states) =>
        !edge.IsLoop
        && IsState(states, edge.From, RunCardState.Completed)
        && states.GetValueOrDefault(edge.To) is { } target
        && target != RunCardState.Pending;

    /// <summary>
    /// The edges work was handed along between two snapshots. A node that
    /// goes live again after a failure is a retry, not a handoff.
    /// </summary>
    public static IReadOnlyList<RunEdge> Handoffs(
        IReadOnlyList<RunEdge> edges,
        IReadOnlyDictionary<string, string>? before,
        IReadOnlyDictionary<string, string> after) =>
        before is null
            ? []
            : [.. edges.Where(e => Flows(e, edges, after)
                && !Flows(e, edges, before)
                && !IsState(before, e.To, RunCardState.Failed))];

    /// <summary>What the capsule says: a short answer given at the source, else what its role hands over.</summary>
    public static string BatonText(string role, string? answer)
    {
        if (answer is { Length: > 0 and <= 24 })
        {
            return answer;
        }

        return role.ToLowerInvariant() switch
        {
            "architect" => "requirements",
            "orchestrator" => "plan",
            "implementer" => "changes",
            "consolidate" => "findings",
            var r when r.Contains("review", StringComparison.Ordinal) => "review",
            _ => "handoff",
        };
    }

    private static bool IsState(IReadOnlyDictionary<string, string> states, string id, string state) =>
        states.GetValueOrDefault(id) == state;
}
