namespace AgentFlowCode.Domain;

/// <summary>
/// A user task that executes a workflow of the catalog against a backlog item
/// of a project. The task no longer carries workflow YAML; it references the
/// catalog entry (<see cref="WorkflowId"/>).
/// </summary>
public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Project the task belongs to, if it was created within one.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Catalog workflow the task executes.</summary>
    public Guid WorkflowId { get; set; }

    /// <summary>Backlog item the task works on, if it was created from one (manual tasks have none).</summary>
    public Guid? BacklogItemId { get; set; }

    /// <summary>Set for a run over a whole backlog (ADR 0046).</summary>
    public Guid? BacklogId { get; set; }

    /// <summary>The items that run may plan and start; no others.</summary>
    public List<Guid> BacklogItemIds { get; set; } = [];

    /// <summary>Branch its work starts from and goes back to; null is the one of the repository.</summary>
    public string? BaseBranch { get; set; }

    /// <summary>The event that started it, such as "release.failed"; null when a person or the backlog did (ADR 0065).</summary>
    public string? StartedBy { get; set; }

    /// <summary>The workflows whose runs led to that event: none of them is started by it again.</summary>
    public List<Guid> StartedByWorkflows { get; set; } = [];

    /// <summary>Lifecycle state of the attached task (ADR 0023): Created
    /// until a run is started (StartMode Automatic or a manual start), then
    /// Started. Run progress lives in the run aggregate.</summary>
    public TaskItemState State { get; set; } = TaskItemState.Created;

    public Project? Project { get; set; }

    public WorkflowDefinition? Workflow { get; set; }

    public BacklogItem? BacklogItem { get; set; }

    public List<WorkflowRun> Runs { get; set; } = [];
}
