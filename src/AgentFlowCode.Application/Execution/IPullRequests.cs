namespace AgentFlowCode.Application.Execution;

/// <summary>A pull request (merge request) at the code host.</summary>
public sealed record PullRequest(string Id, string Url)
{
    /// <summary>Its server has no pull requests: both values are the pushed branch (ADR 0058).</summary>
    public bool IsBranch { get; init; }
}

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

    /// <summary>What people with write access say about this commit; comments of others are left out.</summary>
    Task<ReviewReport> ReviewAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken);

    /// <summary>Merges only when the pull request still stands at <paramref name="commit"/>.</summary>
    Task MergeAsync(RunRepository repository, PullRequest pullRequest, string commit, CancellationToken cancellationToken);
}

/// <summary>A running pipeline of the code host.</summary>
public sealed record PipelineRun(string Id, string Url);

/// <summary>Starts pipelines (GitHub workflow, GitLab pipeline, Azure pipeline) with the token of the repository.</summary>
public interface IPipelines
{
    /// <param name="pipeline">File name at GitHub, id at Azure DevOps; GitLab has one per repository.</param>
    Task<PipelineRun> StartAsync(
        RunRepository repository, string pipeline, string branch, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken);

    Task<CheckState> StateAsync(RunRepository repository, PipelineRun run, CancellationToken cancellationToken);
}

public enum ReviewState
{
    Waiting,
    Approved,
    ChangesRequested,
    Merged,
    Closed,
}

/// <param name="Id">The same comment has the same id later.</param>
/// <param name="Place">File and line, if it has one.</param>
public sealed record ReviewComment(string Id, string Author, string? Place, string Text);

public sealed record ReviewReport(ReviewState State, IReadOnlyList<string> People, IReadOnlyList<ReviewComment> Comments);
