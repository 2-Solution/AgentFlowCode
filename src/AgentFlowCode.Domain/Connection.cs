namespace AgentFlowCode.Domain;

public enum ConnectionKind
{
    GitHub,
    GitLab,
    AzureDevOps,
    Jira,
    Ssh,
    Docker,
    Kubernetes,
    Bitbucket,

    /// <summary>Gitea or Forgejo.</summary>
    Gitea,
    Linear,
    YouTrack,
    OpenProject,
    Redmine,
    ServiceNow,

    /// <summary>Any system that sends its tickets here (ADR 0057).</summary>
    Webhook,

    /// <summary>A git server without pull requests, by https or ssh (ADR 0058).</summary>
    Git,

    /// <summary>A server with tools for agents (MCP, ADR 0067).</summary>
    Mcp,

    /// <summary>A channel people read: Slack, Mattermost or Google Chat (ADR 0074). Its address is its credential.</summary>
    Chat,

    /// <summary>A channel of Microsoft Teams, by a workflow of Teams.</summary>
    Teams,
}

/// <summary>
/// A place outside that projects work with, set up once (ADR 0055): a code host, a
/// tracker or a server. Repositories, backlogs and stages choose it.
/// </summary>
public sealed class Connection
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public ConnectionKind Kind { get; set; }

    /// <summary>Null is the public service; else a URL, user@host, docker host or kubernetes context.</summary>
    public string? Address { get; set; }

    /// <summary>NAME of the variable with the token, key or kubeconfig (ADR 0012), or the reference to <see cref="ProtectedToken"/>.</summary>
    public string? CredentialEnvVar { get; set; }

    /// <summary>The token itself, encrypted; never leaves the server.</summary>
    public string? ProtectedToken { get; set; }

    /// <summary>Every project may use it, also later ones.</summary>
    public bool ForAllProjects { get; set; }

    /// <summary>The projects that may use it, when not all may.</summary>
    public List<Guid> ProjectIds { get; set; } = [];

    /// <summary>A tool server: the tools agents may use that only read.</summary>
    public List<string> ReadTools { get; set; } = [];

    /// <summary>A tool server: the tools that change something and steps may use where the workflow says so.</summary>
    public List<string> ChangeTools { get; set; } = [];

    public bool IsServer => Kind is ConnectionKind.Ssh or ConnectionKind.Docker or ConnectionKind.Kubernetes;

    /// <summary>A place where people are told something; whoever knows its address can post, so that is a secret.</summary>
    public bool IsChannel => Kind is ConnectionKind.Chat or ConnectionKind.Teams;

    /// <summary>There is no public service of this kind, only servers of their own.</summary>
    public bool NeedsAddress => Kind is ConnectionKind.Jira or ConnectionKind.Gitea or ConnectionKind.YouTrack
        or ConnectionKind.OpenProject or ConnectionKind.Redmine or ConnectionKind.ServiceNow or ConnectionKind.Git or ConnectionKind.Mcp;

    public bool IsFor(Guid projectId) => this.ForAllProjects || this.ProjectIds.Contains(projectId);

    /// <summary>The host a credential of this connection may be sent to.</summary>
    public string? Host => HostOf(this.Address) ?? this.Kind switch
    {
        ConnectionKind.GitHub => "github.com",
        ConnectionKind.GitLab => "gitlab.com",
        ConnectionKind.AzureDevOps => "dev.azure.com",
        ConnectionKind.Bitbucket => "bitbucket.org",
        ConnectionKind.Linear => "linear.app",
        _ => null,
    };

    /// <summary>The host of a URL or of git@host:path; null for a short form such as owner/repo.</summary>
    public static string? HostOf(string? address)
    {
        if (Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) && uri.Host.Length > 0)
        {
            return uri.Host.ToLowerInvariant() is var host && host is "www.github.com" or "api.github.com" ? "github.com" : host;
        }

        var at = address?.IndexOf('@') ?? -1;
        var colon = at < 0 ? -1 : address!.IndexOf(':', at);
        return colon < 0 ? null : address![(at + 1)..colon].Trim().ToLowerInvariant();
    }
}

public enum ConnectionUseKind
{
    Repository,
    Backlog,
    Stage,
}

/// <summary>What of a project works with a connection.</summary>
public sealed record ConnectionUse(Guid ConnectionId, ConnectionUseKind Kind, Guid Id, string Name, Guid ProjectId, string ProjectName);
