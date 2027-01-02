namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// Everything a canvas node card shows (ADR 0025 markup, ADR 0027 mapping):
/// title, state, meta lines, the question chip, the fork mark and the node
/// run details. A pure value so the run-graph/editor mapping and the widget
/// rendering are testable without Blazor.
/// </summary>
/// <param name="Title">Node title (first line of the card).</param>
/// <param name="State">Normalized lowercase state ("pending", "running", ...).</param>
/// <param name="IsFork">Parallel fork node (dashed accent border, ⑃ mark).</param>
/// <param name="QuestionText">Question chip text, or null when the node asks nothing.</param>
/// <param name="Meta">One meta line each (agent/role/harness, iteration, loop target...).</param>
/// <param name="Output">Latest run output snippet, or null.</param>
/// <param name="Error">Latest run error snippet, or null.</param>
public sealed record NodeCard(
    string Title,
    string State,
    bool IsFork,
    string? QuestionText,
    IReadOnlyList<string> Meta,
    string? Output,
    string? Error)
{
    /// <summary>Who does the step (issue #89).</summary>
    public RunView.RunCardKind Actor { get; init; } = RunView.RunCardKind.Agent;

    public static NodeCard Empty(string title) =>
        new(title, NodeStateVisuals.Pending, false, null, [], null, null);
}

/// <summary>
/// Maps raw states to the canvas visuals (issue #14): the state string the
/// widget's CSS classes are built from, the badge class and the badge label.
/// Pure functions over the strings the API and the workflow model produce;
/// identical to the mapping the ADR 0025 canvas applied inline.
/// </summary>
public static class NodeStateVisuals
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Completed = "completed";
    public const string WaitingForUser = "waitingforuser";
    public const string Failed = "failed";
    public const string Paused = "paused";

    private static readonly HashSet<string> Known =
        [Completed, Running, WaitingForUser, Failed, Paused, Pending];

    /// <summary>
    /// The state a node shows: normalized to lowercase, unknown values fall
    /// back to <see cref="Pending"/>.
    /// </summary>
    public static string Normalize(string? state)
    {
        var normalized = state?.Trim().ToLowerInvariant() ?? string.Empty;
        return Known.Contains(normalized) ? normalized : Pending;
    }

    /// <summary>Badge CSS class (app.css .badge-*).</summary>
    public static string BadgeClass(string state) => state switch
    {
        Completed => "badge-completed",
        WaitingForUser => "badge-waiting",
        Running => "badge-running",
        Failed => "badge-failed",
        Paused => "badge-paused",
        _ => "badge-pending",
    };

    /// <summary>Short badge label ("waitingforuser" → "Waiting").</summary>
    public static string Label(string state) => state switch
    {
        WaitingForUser => L.T("Waiting"),
        Paused => L.T("Paused"),
        _ when state.Length > 0 => char.ToUpperInvariant(state[0]) + state[1..],
        _ => Pending,
    };

    /// <summary>
    /// True while a node of this state shows the live running/waiting
    /// markers on the live canvas (ADR 0025: `is-running` / `is-waiting`).
    /// </summary>
    public static bool IsRunningMarker(string state) => state == Running;

    /// <summary>True while a node of this state shows the waiting marker.</summary>
    public static bool IsWaitingMarker(string state) =>
        state is WaitingForUser or Paused;

    /// <summary>
    /// True while this node is the active element (the pulsing accent ring,
    /// issue #13): the node the run currently sits on.
    /// </summary>
    public static bool IsActive(string nodeId, string? activeNodeId) =>
        activeNodeId is not null && nodeId == activeNodeId;

    /// <summary>
    /// True while work visibly flows along an edge that ends at this state's
    /// node (live edges: the source is done and the run is still active).
    /// </summary>
    public static bool IsLiveEdgeSource(string state) => state is Completed or Running;
}