namespace AgentFlowCode.Application.Execution;

/// <summary>The repository a run works on.</summary>
/// <param name="RunId">Names the worktree and the branch.</param>
/// <param name="Repository">Directory of the local repository.</param>
/// <param name="BaseBranch">Branch to start from; null for the one checked out.</param>
/// <param name="TokenEnvVar">NAME of the variable with the token of the code host (ADR 0012).</param>
public sealed record RunRepository(Guid RunId, string Repository, string? BaseBranch, string? TokenEnvVar = null);

/// <summary>The git worktree of a run.</summary>
public sealed record RunWorktree(string Path, string Branch, string BaseCommit, string BaseBranch)
{
    /// <summary>Git directory of the worktree; an agent cannot change it.</summary>
    public string? GitDirectory { get; init; }
}

/// <summary>One step for a coding agent.</summary>
/// <param name="Harness">claude, codex or copilot.</param>
/// <param name="Worktree">Directory it works in.</param>
/// <param name="Prompt">The whole briefing.</param>
/// <param name="MayWrite">True when the step may change files.</param>
/// <param name="MayUseShell">True when the step may run commands.</param>
public sealed record CodingStep(string Harness, RunWorktree Worktree, string Prompt, bool MayWrite, bool MayUseShell = true);

/// <summary>Result of the commands of a check step.</summary>
public sealed record CommandResult(bool Passed, string Output);

/// <summary>Runs coding agents (command line programs) in the worktree of a run (ADR 0034).</summary>
public interface ICodingAgents
{
    /// <summary>Null when the harness can run here, otherwise the reason why not.</summary>
    string? WhyUnavailable(string? harness);

    /// <summary>Creates the worktree of the run, or returns the one it has.</summary>
    Task<RunWorktree> OpenWorktreeAsync(RunRepository repository, CancellationToken cancellationToken);

    /// <summary>Runs the agent and returns its final answer.</summary>
    Task<string> RunAsync(CodingStep step, CancellationToken cancellationToken);

    /// <summary>Commits what the implementer left; returns what changed since the base commit.</summary>
    Task<string> CheckpointAsync(RunWorktree worktree, string message, CancellationToken cancellationToken);

    /// <summary>The commit the worktree stands at.</summary>
    Task<string> HeadAsync(RunWorktree worktree, CancellationToken cancellationToken);

    /// <summary>Runs commands one after the other in the worktree until one fails.</summary>
    Task<CommandResult> RunCommandsAsync(RunWorktree worktree, IReadOnlyList<string> commands, CancellationToken cancellationToken);

    /// <summary>The files changed since the base commit, with their lines.</summary>
    Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(RunWorktree worktree, CancellationToken cancellationToken);

    /// <summary>The files changed since the base commit, or an empty text.</summary>
    Task<string> ChangesAsync(RunWorktree worktree, CancellationToken cancellationToken);
}

/// <summary>Names of the harnesses that are coding agents.</summary>
public static class CodingHarness
{
    public const string Claude = "claude";
    public const string Codex = "codex";
    public const string Copilot = "copilot";

    public static bool IsKnown(string harness) => harness.ToLowerInvariant() is Claude or Codex or Copilot;
}
