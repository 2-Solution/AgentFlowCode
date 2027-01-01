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

    public Project? Project { get; set; }

    public WorkflowDefinition? Workflow { get; set; }

    public BacklogItem? BacklogItem { get; set; }

    public List<WorkflowRun> Runs { get; set; } = [];
}
