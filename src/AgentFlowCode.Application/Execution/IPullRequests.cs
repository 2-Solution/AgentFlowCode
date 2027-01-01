namespace AgentFlowCode.Application.Execution;

/// <summary>A pull request (merge request) at the code host.</summary>
public sealed record PullRequest(string Id, string Url);

/// <summary>What the checks of the code host say about one commit.</summary>
public enum CheckState
{
    /// <summary>The host knows no check for the commit.</summary>
    None,
    Pending,
    Passed,
    Failed,
}

/// <summary>Checks of one commit; <paramref name="Details"/> names the failed ones.</summary>
public sealed record CheckReport(CheckState State, string Details);

/// <summary>Pushes the branch of a run and works with its pull request (ADR 0035).</summary>
public interface IPullRequests
{
    /// <summary>Pushes the commit and opens the pull request, or returns the open one of the branch.</summary>
    Task<PullRequest> OpenAsync(
        RunRepository repository, RunWorktree worktree, string title, string body, CancellationToken cancellationToken);

    Task<CheckReport> ChecksAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken);

    /// <summary>Merges only when the pull request still stands at <paramref name="commit"/>.</summary>
    Task MergeAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken);
}
