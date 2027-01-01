namespace AgentFlowCode.Domain;

/// <summary>
/// Where a project backlog comes from. The wiring (connection config,
/// credentials by env reference) lives on the project, workflows stay
/// source-agnostic.
/// </summary>
public enum BacklogSourceType
{
    Jira,
    GitHub,
    GitLab,
    Local,
}
