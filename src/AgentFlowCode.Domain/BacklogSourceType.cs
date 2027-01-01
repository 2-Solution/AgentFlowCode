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

    /// <summary>Azure Boards work items via the Azure DevOps REST API (ADR 0019).</summary>
    AzureDevOps,

    /// <summary>Gitea or Forgejo.</summary>
    Gitea,
    Linear,
    YouTrack,
    OpenProject,
    Redmine,
    ServiceNow,

    /// <summary>Another system sends its tickets here (ADR 0057).</summary>
    Webhook,
}

public static class BacklogSourceTypes
{
    /// <summary>Tickets there carry free labels; without them wave and worker of the plan are kept here only.</summary>
    public static bool HasLabels(this BacklogSourceType type) =>
        type is not (BacklogSourceType.OpenProject or BacklogSourceType.Redmine or BacklogSourceType.ServiceNow);
}
