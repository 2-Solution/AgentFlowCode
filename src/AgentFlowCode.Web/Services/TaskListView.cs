namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;

/// <summary>Filter and order of the task list; it stands in the address, so it survives a visit to a run.</summary>
public sealed record TaskListView(string? Search = null, string? State = null, string? Project = null, string? Workflow = null, string Sort = "created", bool Descending = true)
{
    public const string NotStarted = "NotStarted";

    /// <summary>The states by urgency: what needs a person comes first.</summary>
    public static IReadOnlyList<(string Key, string Text)> States { get; } =
    [
        ("WaitingForUser", "Waiting for you"), ("Failed", "Failed"), ("Paused", "Paused"), ("Running", "Running"),
        ("Pending", "Starting"), (NotStarted, "Not started"), ("Completed", "Completed"),
    ];

    public bool IsFiltered => this.Search is not null || this.State is not null || this.Project is not null || this.Workflow is not null;

    public static string StateOf(TaskDto task) => task.Run?.State ?? NotStarted;

    public static string WorkflowOf(TaskDto task) => task.WorkflowTitle ?? task.WorkflowName ?? string.Empty;

    /// <summary>A click on a column: first its natural order, then the other way round.</summary>
    public TaskListView SortBy(string column) =>
        this with { Sort = column, Descending = this.Sort == column ? !this.Descending : column is "created" or "since" };

    public IReadOnlyList<TaskDto> Apply(IEnumerable<TaskDto> tasks)
    {
        var found = tasks.Where(t =>
            (this.State is null || StateOf(t) == this.State)
            && (this.Project is null || t.ProjectName == this.Project)
            && (this.Workflow is null || WorkflowOf(t) == this.Workflow)
            && (this.Search is null || new[] { t.Title, t.Description, t.ProjectName, WorkflowOf(t), t.Run?.Step }
                .Any(text => text?.Contains(this.Search, StringComparison.CurrentCultureIgnoreCase) == true)))
            .OrderByDescending(t => t.CreatedAt); // The newest first among equals.
        return this.Sort switch
        {
            "state" => this.By(found, Urgency),
            "title" => this.By(found, t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            "project" => this.By(found, t => t.ProjectName ?? string.Empty, StringComparer.CurrentCultureIgnoreCase),
            "workflow" => this.By(found, WorkflowOf, StringComparer.CurrentCultureIgnoreCase),
            "since" => this.By(found, t => t.Run?.Since ?? t.CreatedAt),
            _ => this.By(found, t => t.CreatedAt),
        };
    }

    private static int Urgency(TaskDto task)
    {
        var index = States.ToList().FindIndex(s => s.Key == StateOf(task));
        return index < 0 ? States.Count : index;
    }

    private IReadOnlyList<TaskDto> By<T>(IEnumerable<TaskDto> tasks, Func<TaskDto, T> key, IComparer<T>? comparer = null) =>
        [.. this.Descending ? tasks.OrderByDescending(key, comparer) : tasks.OrderBy(key, comparer)];
}
