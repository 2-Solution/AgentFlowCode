namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Domain;

/// <summary>The repository a run works on.</summary>
/// <param name="RunId">Names the worktree and the branch.</param>
/// <param name="Repository">Address, or the path of a repository on this server.</param>
/// <param name="BaseBranch">Branch to start from and to go back to; null for the default one.</param>
/// <param name="TokenEnvVar">NAME of the variable with the token of the code host (ADR 0012).</param>
public sealed record RunRepository(Guid RunId, string Repository, string? BaseBranch, string? TokenEnvVar = null)
{
    public RepositorySourceType Source { get; init; } = RepositorySourceType.LocalGit;

    public Guid? ConnectionId { get; init; }

    public static RunRepository Of(Guid runId, ProjectRepository repository, string? baseBranch = null) =>
        new(runId, repository.Location.Trim(), string.IsNullOrWhiteSpace(baseBranch) ? repository.DefaultBranch : baseBranch.Trim(), repository.TokenEnvVar)
        {
            Source = repository.SourceType,
            ConnectionId = repository.ConnectionId,
        };
}

/// <summary>The git worktree of a run.</summary>
public sealed record RunWorktree(string Path, string Branch, string BaseCommit, string BaseBranch)
{
    /// <summary>Git directory of the worktree; an agent cannot change it.</summary>
    public string? GitDirectory { get; init; }

    /// <summary>Labels the runner must have for the step that is done in it (ADR 0060).</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>NAMES of variables of the runner that this step gets (ADR 0066).</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>How long its commands may take; null for the setting of the server.</summary>
    public int? Minutes { get; init; }
}

/// <summary>One step for a coding agent.</summary>
/// <param name="Harness">claude, codex or copilot.</param>
/// <param name="Worktree">Directory it works in.</param>
/// <param name="Prompt">The whole briefing.</param>
/// <param name="MayWrite">True when the step may change files.</param>
/// <param name="MayUseShell">True when the step may run commands.</param>
public sealed record CodingStep(string Harness, RunWorktree Worktree, string Prompt, bool MayWrite, bool MayUseShell = true)
{
    /// <summary>What it may use besides its files (ADR 0067).</summary>
    public IStepTools? Tools { get; init; }
}

/// <param name="Problem">Why it cannot run here at all.</param>
/// <param name="By">"subscription", "API key", "own server", or null when it has no access to a model.</param>
public sealed record AgentSignIn(string Harness, string? Problem, string? By)
{
    /// <summary>What the server could use: "subscription", "API key", "own server".</summary>
    public IReadOnlyList<string> Ways { get; init; } = [];

    /// <summary>What was chosen for it; null when nobody set it up.</summary>
    public AgentAccess? Access { get; init; }

    public InferenceSystem? Endpoint { get; init; }
}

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

    /// <summary>A worktree for one work package, at the commit the run stands at (ADR 0048).</summary>
    Task<RunWorktree> OpenPackageAsync(RunWorktree run, int number, CancellationToken cancellationToken);

    /// <summary>Merges the commits of a package into the worktree of the run; false, and nothing changed, when they collide.</summary>
    Task<bool> TakeOverAsync(RunWorktree run, RunWorktree package, string title, CancellationToken cancellationToken);

    Task RemovePackageAsync(RunWorktree run, RunWorktree package, CancellationToken cancellationToken);

    /// <summary>Removes the worktree of a run with its branch and its copy of the repository.</summary>
    Task RemoveRunAsync(RunWorktree run, CancellationToken cancellationToken);

    /// <summary>Which agents can work, and whether they are signed in.</summary>
    Task<IReadOnlyList<AgentSignIn>> SignInsAsync(CancellationToken cancellationToken);

    /// <summary>The commit the worktree stands at.</summary>
    Task<string> HeadAsync(RunWorktree worktree, CancellationToken cancellationToken);

    /// <summary>Runs commands one after the other in the worktree until one fails.</summary>
    Task<CommandResult> RunCommandsAsync(RunWorktree worktree, IReadOnlyList<string> commands, CancellationToken cancellationToken);

    /// <summary>The files changed since the base commit, with their lines.</summary>
    Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(RunWorktree worktree, CancellationToken cancellationToken);

    /// <summary>What the run changed, line by line; null when its worktree is not there any more, or not yet.</summary>
    Task<CodeChange?> ChangeOfAsync(RunRepository repository, CancellationToken cancellationToken);

    /// <summary>The files changed since the base commit, or an empty text.</summary>
    Task<string> ChangesAsync(RunWorktree worktree, CancellationToken cancellationToken);
}

/// <summary>Names of the harnesses that are coding agents.</summary>
public static class CodingHarness
{
    public const string Claude = "claude";
    public const string Codex = "codex";
    public const string Copilot = "copilot";
    public const string Gemini = "gemini";
    public const string OpenCode = "opencode";

    public static IReadOnlyList<string> All { get; } = [Claude, Codex, Copilot, Gemini, OpenCode];

    public static bool IsKnown(string harness) => All.Contains(harness.ToLowerInvariant());
}
