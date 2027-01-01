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

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<ProjectRepository> Repositories { get; set; } = [];

    public List<ProjectBacklog> Backlogs { get; set; } = [];
}
