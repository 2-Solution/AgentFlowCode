namespace AgentFlowCode.Domain;

/// <summary>
/// A repository of a project with its source wiring. Credentials are stored
/// by env reference only (the NAME of the environment variable, ADR 0012).
/// </summary>
public sealed class ProjectRepository
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProjectId { get; set; }

    public string Name { get; set; } = string.Empty;

    public RepositorySourceType SourceType { get; set; } = RepositorySourceType.LocalGit;

    /// <summary>
    /// Path on the server (localGit), URL (a code host or git server), or Azure DevOps location
    /// (ADR 0019: "org/project/repo" for the cloud, an absolute clone URL
    /// for Azure DevOps Server).
    /// </summary>
    public string Location { get; set; } = string.Empty;

    public string? DefaultBranch { get; set; }

    /// <summary>Name of the environment variable holding the access token.</summary>
    public string? TokenEnvVar { get; set; }

    /// <summary>The connection it uses (ADR 0055); address and credential above are copies of it.</summary>
    public Guid? ConnectionId { get; set; }
}
