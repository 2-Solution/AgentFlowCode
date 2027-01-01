namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>A step with fixed rules that the system does itself (YAML <c>kind: System</c>, ADR 0035).</summary>
/// <param name="Operation">One of <see cref="SystemOperation"/>.</param>
/// <param name="Commands">Shell commands of <see cref="SystemOperation.Checks"/>.</param>
/// <param name="OnFailure">Step that gets the output of a failed check; null ends the run.</param>
/// <param name="MaxLoops">How often a failure goes back.</param>
public sealed record SystemSpec(string Operation, IReadOnlyList<string> Commands, string? OnFailure, int MaxLoops);

public static class SystemOperation
{
    /// <summary>Runs commands in the worktree; the exit code decides.</summary>
    public const string Checks = "checks";

    /// <summary>Pushes the branch and opens a pull request, or updates the one there is.</summary>
    public const string OpenPullRequest = "openPullRequest";

    /// <summary>Waits for the checks of the code host.</summary>
    public const string AwaitChecks = "awaitChecks";

    /// <summary>Merges the pull request; refused unless this commit passed its checks.</summary>
    public const string MergePullRequest = "mergePullRequest";

    public static readonly IReadOnlyList<string> All = [Checks, OpenPullRequest, AwaitChecks, MergePullRequest];
}

/// <summary>What an agent may use in a step (YAML <c>agent.tools</c>).</summary>
public static class AgentTool
{
    public const string Read = "read";
    public const string Write = "write";
    public const string Shell = "shell";

    public static readonly IReadOnlyList<string> All = [Read, Write, Shell];

    /// <summary>Only the implementer writes unless the workflow says otherwise.</summary>
    public static IReadOnlyList<string> DefaultFor(string role) =>
        string.Equals(role, "implementer", StringComparison.OrdinalIgnoreCase) ? All : [Read, Shell];
}
