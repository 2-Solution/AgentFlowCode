namespace AgentFlowCode.Domain;

/// <summary>
/// Internal state vocabulary of a backlog item (ADR 0023). Source-specific
/// states (GitHub issue state, Azure DevOps System.State, Jira/GitLab
/// statuses) are mapped onto this vocabulary in one place,
/// <see cref="BacklogItemStateMapping"/>; project automation rules
/// (<see cref="Project.RequiredItemState"/>) key on it, never on raw
/// source state strings.
/// </summary>
public enum BacklogItemState
{
    Open,

    InProgress,

    Done,

    Closed,
}

/// <summary>
/// Maps the source-specific item states onto the internal vocabulary
/// (ADR 0023). One place: the connectors call this, nothing else parses
/// raw source states.
/// </summary>
public static class BacklogItemStateMapping
{
    /// <summary>
    /// GitHub: the issue state field ("open"/"closed"). The connector only
    /// lists open issues, but the mapping covers both for completeness.
    /// Unknown values map to Open (an unreadable state must not silently
    /// exclude an item from automation).
    /// </summary>
    public static BacklogItemState FromGitHub(string? issueState, IEnumerable<string>? labels = null) => issueState is not null
        && issueState.Equals("closed", StringComparison.OrdinalIgnoreCase)
        ? BacklogItemState.Closed
        : labels?.Contains(InProgressLabel, StringComparer.OrdinalIgnoreCase) == true ? BacklogItemState.InProgress
        : BacklogItemState.Open;

    /// <summary>GitHub and GitLab only know open and closed; this label says the rest.</summary>
    public const string InProgressLabel = "in-progress";

    public static BacklogItemState FromGitLab(string? state, IEnumerable<string>? labels) =>
        FromGitHub(state, labels);

    /// <summary>Jira: the category of the status; the names of the statuses are free there.</summary>
    public static BacklogItemState FromJira(string? category) => category switch
    {
        "indeterminate" => BacklogItemState.InProgress,
        "done" => BacklogItemState.Done,
        _ => BacklogItemState.Open,
    };

    /// <summary>
    /// Azure DevOps System.State (ADR 0019): Active/New/Proposed (and
    /// unknown states) map to Open, Resolved/Committed to InProgress,
    /// Closed/Done/Removed to Closed. Custom process states may need
    /// further entries — they degrade to Open, never to an exclusion.
    /// </summary>
    public static BacklogItemState FromAzureDevOps(string? systemState) => systemState?.Trim().ToLowerInvariant() switch
    {
        "resolved" or "committed" => BacklogItemState.InProgress,
        "closed" or "done" or "removed" => BacklogItemState.Closed,
        _ => BacklogItemState.Open,
    };

    /// <summary>
    /// Local items have no upstream lifecycle: they start Open.
    /// </summary>
    public static BacklogItemState FromLocal() => BacklogItemState.Open;
}
