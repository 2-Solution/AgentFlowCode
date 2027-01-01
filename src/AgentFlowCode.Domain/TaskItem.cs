namespace AgentFlowCode.Domain;

/// <summary>
/// A user task that is executed against a declarative workflow definition.
/// Named <c>TaskItem</c> to avoid the clash with <see cref="Task"/>.
/// </summary>
public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// The declarative workflow definition this task is executed with (1:1 for the first slice).
    /// </summary>
    public WorkflowDefinition Definition { get; set; } = null!;

    public List<WorkflowRun> Runs { get; set; } = [];
}
