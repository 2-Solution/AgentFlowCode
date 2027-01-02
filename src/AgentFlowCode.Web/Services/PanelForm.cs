namespace AgentFlowCode.Web.Services;

using Microsoft.AspNetCore.Components;

/// <summary>What every form at the side needs: it closes, it reports a change, and it says what went wrong.</summary>
public abstract class PanelForm : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = null!;

    [Parameter] public EventCallback OnClose { get; set; }

    [Parameter] public EventCallback OnChanged { get; set; }

    protected IReadOnlyList<string> Errors { get; private set; } = [];

    protected bool Busy { get; private set; }

    protected async Task TryAsync(Func<Task> action)
    {
        if (this.Busy)
        {
            return;
        }

        (this.Errors, this.Busy) = ([], true);
        try
        {
            await action();
            await this.OnChanged.InvokeAsync();
        }
        catch (WorkflowValidationException e)
        {
            this.Errors = [.. e.Errors];
        }
        catch (HttpRequestException e)
        {
            this.Errors = [e.StatusCode == System.Net.HttpStatusCode.Forbidden ? "You may not change this." : "The server does not answer."];
        }
        finally
        {
            this.Busy = false;
        }
    }

    protected static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The API names a source "LocalGit", and takes "localGit".</summary>
    protected static string Spelled(string source) => source switch
    {
        "GitHub" => "github",
        "GitLab" => "gitlab",
        _ => char.ToLowerInvariant(source[0]) + source[1..],
    };

    public static string KindName(string kind) => kind.ToLowerInvariant() switch
    {
        "github" => "GitHub",
        "gitlab" => "GitLab",
        "azuredevops" => "Azure DevOps",
        "jira" => "Jira",
        "bitbucket" => "Bitbucket",
        "gitea" => "Gitea / Forgejo",
        "linear" => "Linear",
        "youtrack" => "YouTrack",
        "openproject" => "OpenProject",
        "redmine" => "Redmine",
        "servicenow" => "ServiceNow",
        "webhook" => "Other system",
        "mcp" => "Tool server (MCP)",
        "ssh" => "Server by SSH",
        "docker" => "Docker host",
        "kubernetes" => "Kubernetes",
        "git" => "Other Git repository",
        "localgit" => "Git on this server",
        "local" => "Kept in AgentFlowCode",
        _ => kind,
    };
}
