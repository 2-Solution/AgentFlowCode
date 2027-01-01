namespace AgentFlowCode.Domain;

/// <summary>
/// Where a project repository comes from. The wiring (URL, credentials by
/// env reference) lives on the project, workflows stay source-agnostic.
/// </summary>
public enum RepositorySourceType
{
    LocalGit,
    GitHub,
    GitLab,
}
