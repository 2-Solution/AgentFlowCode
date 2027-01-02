namespace AgentFlowCode.Api.Contracts;

/// <param name="Problem">Why the branches cannot be read.</param>
public sealed record BranchesResponse(IReadOnlyList<BranchDto> Branches, string? Problem = null);

/// <param name="IsPushed">False while only the run that works on it has it.</param>
/// <param name="Run">The run it belongs to.</param>
public sealed record BranchDto(
    string Name, string Commit, string Subject, string Author, DateTimeOffset At, int Ahead, int Behind, bool IsDefault, bool IsPushed, WorkRunDto? Run = null);

/// <summary>The run behind a branch or a pull request.</summary>
public sealed record WorkRunDto(Guid TaskId, string Title, string State);

/// <param name="HasNone">The server of the repository knows no pull requests.</param>
public sealed record RepositoryPullRequestsDto(Guid RepositoryId, string Repository, IReadOnlyList<PullRequestDto> PullRequests, string? Problem = null, bool HasNone = false);

/// <param name="State">Open, Merged or Closed.</param>
/// <param name="Checks">None, Pending, Passed or Failed; null when not known.</param>
/// <param name="ChecksText">Names the failed ones.</param>
/// <param name="Review">Waiting, Approved or ChangesRequested; null when not known.</param>
/// <param name="Reviewers">Who approved it or asked for changes.</param>
public sealed record PullRequestDto(
    string Id, string Title, string Url, string Author, string From, string To, string State, bool IsDraft, DateTimeOffset? Changed,
    string? Checks = null, string? ChecksText = null, string? Review = null, IReadOnlyList<string>? Reviewers = null, bool? HasConflicts = null, WorkRunDto? Run = null);
