namespace AgentFlowCode.Application;

using AgentFlowCode.Domain;

/// <summary>A run in the list of runs.</summary>
/// <param name="Item">Key of the ticket it works on.</param>
public sealed record RunListEntry(
    Guid RunId, Guid TaskId, string Title, string? Item, string? Project, string Workflow, RunState State, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt)
{
    /// <summary>Which run of its task this is, counted from 1.</summary>
    public int Number { get; init; } = 1;

    /// <summary>How many runs the task has.</summary>
    public int Of { get; init; } = 1;

    public Guid? ProjectId { get; init; }
}

/// <summary>Filter and order of the list of runs (issue #77).</summary>
/// <param name="Sort">started, state, title, project or workflow.</param>
public sealed record RunListView(string? Search = null, string? State = null, string? Project = null, string? Workflow = null, string Sort = "started", bool Descending = true)
{
    /// <summary>By urgency: what needs a person comes first.</summary>
    public static IReadOnlyList<(string Key, string Text)> States { get; } =
        [("WaitingForUser", "Waiting for you"), ("Failed", "Failed"), ("Paused", "Paused"), ("Running", "Running"), ("Pending", "Starting"), ("Completed", "Completed")];

    public bool IsFiltered => this.Search is not null || this.State is not null || this.Project is not null || this.Workflow is not null;

    /// <summary>A click on a column: first its natural order, then the other way round.</summary>
    public RunListView SortBy(string column) => this with { Sort = column, Descending = this.Sort == column ? !this.Descending : column == "started" };

    public IReadOnlyList<RunListEntry> Apply(IEnumerable<RunListEntry> runs)
    {
        var found = runs.Where(r =>
            (this.State is null || r.State.ToString() == this.State) && (this.Project is null || r.Project == this.Project) && (this.Workflow is null || r.Workflow == this.Workflow)
            && (this.Search is null || new[] { r.Title, r.Item, r.Project, r.Workflow }.Any(text => text?.Contains(this.Search, StringComparison.CurrentCultureIgnoreCase) == true)))
            .OrderByDescending(r => r.StartedAt); // The newest first among equals.
        return this.Sort switch
        {
            "state" => this.By(found, r => States.ToList().FindIndex(s => s.Key == r.State.ToString())),
            "title" => this.By(found, r => r.Title, StringComparer.CurrentCultureIgnoreCase),
            "project" => this.By(found, r => r.Project ?? string.Empty, StringComparer.CurrentCultureIgnoreCase),
            "workflow" => this.By(found, r => r.Workflow, StringComparer.CurrentCultureIgnoreCase),
            _ => this.By(found, r => r.StartedAt),
        };
    }

    private IReadOnlyList<RunListEntry> By<T>(IEnumerable<RunListEntry> runs, Func<RunListEntry, T> key, IComparer<T>? comparer = null) =>
        [.. this.Descending ? runs.OrderByDescending(key, comparer) : runs.OrderBy(key, comparer)];
}
