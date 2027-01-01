namespace AgentFlowCode.Domain;

/// <summary>
/// A project groups repositories and backlogs and wires them to real sources
/// (Jira, GitHub, GitLab, local Git). Workflows reference abstract backlog and
/// repository concepts only; the project carries the concrete wiring.
/// </summary>
public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Workflow the project assigns to tasks (ADR 0020): the id of a
    /// catalog workflow — either a global one or a workflow this project
    /// owns itself (a custom workflow, <see cref="WorkflowDefinition.ProjectId"/>).
    /// Soft reference (no foreign key): a workflow can be deleted without
    /// blocking, the assignment then simply resolves to nothing.
    /// </summary>
    public Guid? DefaultWorkflowId { get; set; }

    /// <summary>
    /// Task automation rules (ADR 0023): new backlog items get a task
    /// attached by default, items qualify when their internal state matches
    /// <see cref="RequiredItemState"/>, and <see cref="StartMode"/> decides
    /// whether the attached task starts processing right away.
    /// </summary>
    public bool AutoCreateTasks { get; set; } = ProjectAutomationSettings.Default.AutoCreateTasks;

    public BacklogItemState RequiredItemState { get; set; } = ProjectAutomationSettings.Default.RequiredItemState;

    public TaskStartMode StartMode { get; set; } = ProjectAutomationSettings.Default.StartMode;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<ProjectRepository> Repositories { get; set; } = [];

    public List<ProjectBacklog> Backlogs { get; set; } = [];
}
