namespace AgentFlowCode.Application.Execution;

using System.Collections.Concurrent;
using AgentFlowCode.Domain;

public enum PullRequestState
{
    Open,
    Merged,
    Closed,
}

/// <summary>A pull request as the list of the code host has it.</summary>
/// <param name="From">Branch with the change; with its owner in front when it comes from a copy of somebody else.</param>
/// <param name="Changed">When something happened to it last.</param>
public sealed record PullRequestInfo(
    string Id, string Title, string Url, string Author, string From, string To, string Commit, PullRequestState State, bool IsDraft, DateTimeOffset? Changed)
{
    /// <summary>Null when the list does not say it.</summary>
    public bool? HasConflicts { get; init; }
}

/// <summary>Reads the pull requests of a repository.</summary>
public interface IPullRequestList
{
    /// <returns>All open ones and those closed lately; null when its server has no pull requests.</returns>
    /// <exception cref="InvalidOperationException">Why they cannot be read.</exception>
    Task<IReadOnlyList<PullRequestInfo>?> ListAsync(RunRepository repository, CancellationToken cancellationToken);

    /// <summary>Checks, reviews and conflicts of an open one.</summary>
    Task<PullRequestView> LookAsync(RunRepository repository, PullRequestInfo pullRequest, CancellationToken cancellationToken);
}

/// <summary>A pull request with what is known about it; null stands for not known.</summary>
public sealed record PullRequestView(PullRequestInfo Info, CheckReport? Checks, ReviewReport? Review);

/// <param name="Problem">Why they cannot be read.</param>
/// <param name="HasNone">The server of the repository knows no pull requests.</param>
public sealed record PullRequestPage(IReadOnlyList<PullRequestView> PullRequests, string? Problem = null, bool HasNone = false);

/// <summary>
/// The pull requests of the repositories (ADR 0061). Code hosts limit how often
/// they answer, so all pages share one answer and a pull request is looked at
/// again only when it changed or its checks still run.
/// </summary>
public sealed class PullRequestDesk(IPullRequestList host, TimeProvider? time = null)
{
    private const int LookedAt = 30;
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan AfterProblem = TimeSpan.FromMinutes(1);

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (DateTimeOffset Since, Task<PullRequestPage> Page)> pages = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, PullRequestView View)> looks = new();

    public Task<PullRequestPage> ReadAsync(ProjectRepository repository, CancellationToken cancellationToken)
    {
        var target = RunRepository.Of(Guid.Empty, repository);
        var key = $"{repository.Id}|{repository.Location}|{repository.TokenEnvVar}|{repository.ConnectionId}";
        var now = this.time.GetUtcNow();
        return this.pages.AddOrUpdate(
            key,
            _ => (now, Task.Run(() => this.LoadAsync(key, target), CancellationToken.None)),
            (_, known) => !known.Page.IsCompleted || now - known.Since < (known.Page.Result.Problem is null ? Fresh : AfterProblem)
                ? known : (now, Task.Run(() => this.LoadAsync(key, target), CancellationToken.None))).Page.WaitAsync(cancellationToken);
    }

    private async Task<PullRequestPage> LoadAsync(string key, RunRepository repository)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            if (await host.ListAsync(repository, timeout.Token) is not { } found)
            {
                return new PullRequestPage([], HasNone: true);
            }

            var views = found.Select(p => new PullRequestView(p, null, null)).ToArray();
            var open = Enumerable.Range(0, views.Length).Where(i => found[i].State == PullRequestState.Open).Take(LookedAt);
            await Parallel.ForEachAsync(open, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = timeout.Token }, async (i, token) => views[i] = await this.LookAsync(key, repository, found[i], token));
            return new PullRequestPage(views);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or OperationCanceledException)
        {
            return new PullRequestPage([], e is InvalidOperationException ? e.Message : "The code host does not answer.");
        }
    }

    private async Task<PullRequestView> LookAsync(string key, RunRepository repository, PullRequestInfo info, CancellationToken cancellationToken)
    {
        var id = $"{key}#{info.Id}";
        var now = this.time.GetUtcNow();
        if (this.looks.TryGetValue(id, out var known) && known.View.Info.Commit == info.Commit && known.View.Info.Changed == info.Changed
            && known.View.Checks?.State is CheckState.Passed or CheckState.Failed or CheckState.None && now - known.At < Settled)
        {
            return known.View with { Info = info with { HasConflicts = known.View.Info.HasConflicts } };
        }

        try
        {
            var view = await host.LookAsync(repository, info, cancellationToken);
            this.looks[id] = (now, view);
            return view;
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException)
        {
            return new PullRequestView(info, null, null); // The list still says what it knows.
        }
    }
}
