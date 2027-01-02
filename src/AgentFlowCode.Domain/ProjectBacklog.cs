namespace AgentFlowCode.Domain;

/// <summary>
/// A backlog of a project with its source wiring and the repositories it
/// relates to. Credentials are stored by env reference only (ADR 0012).
/// </summary>
public sealed class ProjectBacklog
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProjectId { get; set; }

    public string Name { get; set; } = string.Empty;

    public BacklogSourceType SourceType { get; set; } = BacklogSourceType.Local;

    /// <summary>Connection URL of the backlog source (Jira/GitHub/GitLab), if any.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Project key within the source (e.g. the Jira project key), if any.</summary>
    public string? ProjectKey { get; set; }

    /// <summary>Name of the environment variable holding the access token.</summary>
    public string? TokenEnvVar { get; set; }

    /// <summary>The connection it uses (ADR 0055); address and credential above are copies of it.</summary>
    public Guid? ConnectionId { get; set; }

    /// <summary>True lets steps change the tickets at the source; off unless somebody switched it on (ADR 0045).</summary>
    public bool WritesBack { get; set; }

    /// <summary>The process its tickets go through (ADR 0068); null is none.</summary>
    public Guid? ProcessId { get; set; }

    /// <summary>Workflow used when no mapping exists for a backlog item's type (ADR 0013).</summary>
    public Guid? DefaultWorkflowId { get; set; }

    /// <summary>Repositories of the same project this backlog relates to.</summary>
    public List<ProjectRepository> Repositories { get; set; } = [];

    /// <summary>Per-item-type workflow wiring of this backlog (ADR 0013).</summary>
    public List<BacklogWorkflowMapping> WorkflowMappings { get; set; } = [];

    public List<BacklogItem> Items { get; set; } = [];
}
