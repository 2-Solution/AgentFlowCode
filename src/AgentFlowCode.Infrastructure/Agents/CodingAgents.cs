namespace AgentFlowCode.Infrastructure.Agents;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using AgentFlowCode.Application.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Starts coding agents as processes on this machine, each run in its own git
/// worktree (ADR 0034). Prompts and answers are never logged.
/// </summary>
public sealed class CodingAgents(IOptions<CodingAgentOptions> options, ILogger<CodingAgents> logger) : ICodingAgents
{
    /// <summary>Everything else of our environment, such as connection strings, stays out of the agent's.</summary>
    private static readonly string[] BasicEnvironment = ["PATH", "HOME", "USER", "LANG", "LC_ALL", "TERM", "TMPDIR", "XDG_RUNTIME_DIR"];

    private readonly CodingAgentOptions options = options.Value;
    private readonly SemaphoreSlim gitLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, RunWorktree> worktrees = new();

    public string? WhyUnavailable(string harness) =>
        !this.options.Enabled ? "coding agents are switched off (CodingAgents:Enabled)."
        : !Path.IsPathFullyQualified(this.options.WorktreeRoot) ? "CodingAgents:WorktreeRoot must be a full path."
        : !this.options.Harnesses.TryGetValue(harness, out var entry) || entry.Command.Length == 0 ? $"CodingAgents:Harnesses:{harness}:Command is not set."
        : !File.Exists(entry.Command) ? $"the program '{entry.Command}' does not exist."
        : null;

    public async Task<RunWorktree> OpenWorktreeAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        await this.gitLock.WaitAsync(cancellationToken);
        try
        {
            if (this.worktrees.TryGetValue(repository.RunId, out var known))
            {
                return known;
            }

            await RequireRepositoryAsync(repository.Repository, cancellationToken);
            var name = repository.RunId.ToString("N")[..12];
            var path = Path.Combine(this.options.WorktreeRoot, name);
            var start = string.IsNullOrWhiteSpace(repository.BaseBranch) ? "HEAD" : repository.BaseBranch;
            var commit = (await GitAsync(repository.Repository, cancellationToken, "rev-parse", "--verify", "--end-of-options", start + "^{commit}")).Trim();
            Directory.CreateDirectory(this.options.WorktreeRoot);
            await GitAsync(repository.Repository, cancellationToken, "worktree", "add", "-b", $"agentflow/{name}", path, commit);
            return this.worktrees[repository.RunId] = new RunWorktree(path, $"agentflow/{name}", commit);
        }
        finally
        {
            this.gitLock.Release();
        }
    }

    public async Task<string> RunAsync(CodingStep step, CancellationToken cancellationToken)
    {
        if (this.WhyUnavailable(step.Harness) is { } reason)
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' cannot run: {reason}");
        }

        var harness = this.options.Harnesses[step.Harness];
        var command = HarnessCommand.For(step, harness.Model);
        var head = step.MayWrite ? null : await StateAsync(step.Worktree, cancellationToken);
        var watch = Stopwatch.StartNew();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(this.options.StepTimeoutMinutes));
        (int ExitCode, string Output, string Error) result;
        try
        {
            result = await RunProcessAsync(
                harness.Command, command.Arguments, step.Worktree.Path, command.StandardInput,
                [.. BasicEnvironment, .. harness.PassEnvironment], timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' was stopped after {this.options.StepTimeoutMinutes} minutes.");
        }

        logger.LogInformation(
            "Coding agent {Harness} ended with code {ExitCode} after {Seconds} s", step.Harness, result.ExitCode, (int)watch.Elapsed.TotalSeconds);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' ended with code {result.ExitCode}: {Tail(result.Error.Length > 0 ? result.Error : result.Output)}");
        }

        if (head is not null && head != await StateAsync(step.Worktree, cancellationToken))
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' changed files although this step only reads.");
        }

        var answer = command.ReadAnswer(result.Output);
        return answer.Length > 0 ? answer : throw new InvalidOperationException($"The coding agent '{step.Harness}' gave no answer.");
    }

    public async Task<string> CheckpointAsync(RunWorktree worktree, string message, CancellationToken cancellationToken)
    {
        await GitAsync(worktree.Path, cancellationToken, "add", "-A");
        if ((await GitAsync(worktree.Path, cancellationToken, "status", "--porcelain")).Length > 0)
        {
            await GitAsync(
                worktree.Path, cancellationToken,
                "-c", "user.name=AgentFlowCode", "-c", "user.email=agentflowcode@localhost", "-c", "commit.gpgsign=false",
                "-c", "core.hooksPath=/dev/null", "commit", "-q", "-m", message);
        }

        return await this.ChangesAsync(worktree, cancellationToken);
    }

    public async Task<string> ChangesAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        (await GitAsync(worktree.Path, cancellationToken, "diff", "--stat", worktree.BaseCommit)).TrimEnd();

    /// <summary>
    /// An empty or wrong directory must never fall back to the repository
    /// around it: git would take the one this program was started in.
    /// </summary>
    private static async Task RequireRepositoryAsync(string directory, CancellationToken cancellationToken)
    {
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)
            || (await GitAsync(directory, cancellationToken, "rev-parse", "--show-prefix")).Trim().Length > 0)
        {
            throw new InvalidOperationException($"'{directory}' is not the top directory of a git repository.");
        }
    }

    /// <summary>Commit and tracked changes; files a test run leaves behind do not count.</summary>
    private static async Task<string> StateAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        await GitAsync(worktree.Path, cancellationToken, "rev-parse", "HEAD")
        + await GitAsync(worktree.Path, cancellationToken, "diff", "HEAD");

    private static async Task<string> GitAsync(string directory, CancellationToken cancellationToken, params string[] arguments)
    {
        var (code, output, error) = await RunProcessAsync("git", arguments, directory, null, BasicEnvironment, cancellationToken);
        return code == 0 ? output : throw new InvalidOperationException($"git {arguments[0]} failed: {Tail(error)}");
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(
        string program, IEnumerable<string> arguments, string directory, string? input, IEnumerable<string> environment, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach (var name in environment)
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                start.Environment[name] = value;
            }
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new InvalidOperationException($"'{program}' could not be started in '{directory}': {e.Message}", e);
        }

        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.StandardInput.WriteAsync((input ?? string.Empty).AsMemory(), cancellationToken);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The program ended without reading; its exit code tells why.
            }

            await process.WaitForExitAsync(cancellationToken);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static string Tail(string text) => text.Trim() is { Length: > 500 } long_ ? "…" + long_[^500..] : text.Trim();
}
