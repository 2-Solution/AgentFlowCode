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

    /// <summary>Path (localGit) or URL (github/gitlab) of the repository.</summary>
    public string Location { get; set; } = string.Empty;

    public string? DefaultBranch { get; set; }

    /// <summary>Name of the environment variable holding the access token.</summary>
    public string? TokenEnvVar { get; set; }
}
