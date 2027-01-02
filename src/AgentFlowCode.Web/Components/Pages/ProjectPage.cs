namespace AgentFlowCode.Web.Components.Pages;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Services;
using Microsoft.AspNetCore.Components;

/// <summary>What the pages of a project share: the project itself, and how a change ends.</summary>
public abstract class ProjectPage : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private Guid loaded;
    private Func<Task>? later;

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

    /// <summary>Counts what arrived by itself, for <see cref="Shared.LiveArea"/>.</summary>
    protected int Arrived { get; private set; }

    /// <summary>How often the page looks for changes; null for a page that stands still.</summary>
    protected virtual TimeSpan? Rhythm => null;

    /// <summary>Reads again what may have changed.</summary>
    protected virtual Task FollowAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Reads from a server that is not ours once the page is shown. So a slow tracker or code
    /// host holds up no page, and the rendering on the server before that does not ask it at all.
    /// </summary>
    protected void Later(Func<Task> read) => this.later = read;

    private async Task ReadLaterAsync(Func<Task> read)
    {
        try
        {
            await read();
            this.StateHasChanged();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            // The next look comes by itself; or the page is closed.
        }
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (this.later is { } read)
        {
            this.later = null;
            _ = this.ReadLaterAsync(read);
        }

        if (firstRender && this.Rhythm is { } rhythm)
        {
            _ = this.KeepFollowingAsync(rhythm, this.stop.Token);
        }
    }

    public void Dispose()
    {
        this.stop.Cancel();
        this.stop.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task KeepFollowingAsync(TimeSpan rhythm, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(rhythm);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (this.Project is null)
                {
                    continue;
                }

                try
                {
                    await this.InvokeAsync(async () =>
                    {
                        await this.FollowAsync(cancellationToken);
                        this.Arrived++;
                        this.StateHasChanged();
                    });
                }
                catch (HttpRequestException)
                {
                    // The API restarts; what is shown stays until it answers again.
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The page is closed.
        }
    }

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
            this.Errors = [L.T("The server did not do it. Try again; if it stays so, look into its log.")];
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
