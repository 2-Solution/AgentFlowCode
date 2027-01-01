namespace AgentFlowCode.Web.Components.Pages;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Services;
using Microsoft.AspNetCore.Components;

/// <summary>What the pages of a project share: the project itself, and how a change ends.</summary>
public abstract class ProjectPage : ComponentBase
{
    private Guid loaded;

    [Parameter]
    public Guid Id { get; set; }

    [Inject]
    protected ApiClient Api { get; set; } = null!;

    protected ProjectDetailDto? Project { get; set; }

    protected bool NotFound { get; private set; }

    protected IReadOnlyList<string> Errors { get; set; } = [];

    protected string? Notice { get; set; }

    protected override async Task OnParametersSetAsync()
    {
        if (this.loaded == this.Id)
        {
            return;
        }

        (this.loaded, this.Project, this.NotFound, this.Errors, this.Notice) = (this.Id, null, false, [], null);
        await this.ReloadAsync();
        if (this.Project is not null)
        {
            await this.TryAsync(this.LoadAsync);
        }
    }

    protected virtual Task LoadAsync() => Task.CompletedTask;

    protected async Task ReloadAsync()
    {
        this.Project = await this.Api.GetProjectAsync(this.Id);
        this.NotFound = this.Project is null;
    }

    /// <summary>Does something and shows why it did not work.</summary>
    protected async Task TryAsync(Func<Task> action)
    {
        (this.Errors, this.Notice) = ([], null);
        try
        {
            await action();
        }
        catch (WorkflowValidationException e)
        {
            this.Errors = [.. e.Errors];
        }
        catch (HttpRequestException)
        {
            this.Errors = ["The server did not do it. Try again; if it stays so, look into its log."];
        }
    }

    /// <summary>The names of the connections; the page also works without them.</summary>
    protected async Task<IReadOnlyList<ConnectionDto>> ConnectionsAsync()
    {
        try
        {
            return (await this.Api.ListConnectionsAsync())?.Connections ?? [];
        }
        catch (HttpRequestException)
        {
            return [];
        }
    }
}
