namespace AgentFlowCode.Domain;

/// <summary>
/// Where a project repository comes from. The wiring (URL, credentials by
/// env reference) lives on the project, workflows stay source-agnostic.
/// </summary>
public enum RepositorySourceType
{
    /// <summary>A git repository on the server of AgentFlowCode, as a path.</summary>
    LocalGit,
    GitHub,
    GitLab,

    /// <summary>An Azure DevOps (Services or Server) Git repository (ADR 0019).</summary>
    AzureDevOps,

    /// <summary>Bitbucket Cloud or Data Center.</summary>
    Bitbucket,

    /// <summary>Gitea or Forgejo.</summary>
    Gitea,

    /// <summary>A git repository anywhere else; its server has no pull requests (ADR 0058).</summary>
    Git,
}
