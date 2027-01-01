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

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<ProjectRepository> Repositories { get; set; } = [];

    public List<ProjectBacklog> Backlogs { get; set; } = [];
}
