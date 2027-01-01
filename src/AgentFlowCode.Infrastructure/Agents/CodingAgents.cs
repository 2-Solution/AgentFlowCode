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

    public string? WhyUnavailable(string? harness) =>
        !this.options.Enabled ? "coding agents are switched off (CodingAgents:Enabled)."
        : !Path.IsPathFullyQualified(this.options.WorktreeRoot) ? "CodingAgents:WorktreeRoot must be a full path."
        : !Path.IsPathFullyQualified(this.options.HomeRoot) ? "CodingAgents:HomeRoot must be a full path."
        : this.options.UseBubblewrap && !File.Exists(Bubblewrap.Program) ? "the sandbox program bubblewrap is not installed."
        : harness is null ? null
        : !this.options.Harnesses.TryGetValue(harness, out var entry) || entry.Command.Length == 0 ? $"CodingAgents:Harnesses:{harness}:Command is not set."
        : !File.Exists(entry.Command) ? $"the program '{entry.Command}' does not exist."
        : null;

    public async Task<RunWorktree> OpenWorktreeAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        if (this.WhyUnavailable(null) is { } reason)
        {
            throw new InvalidOperationException($"Work in a repository is not possible: {reason}");
        }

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
            var baseBranch = string.IsNullOrWhiteSpace(repository.BaseBranch)
                ? (await GitAsync(repository.Repository, cancellationToken, "rev-parse", "--abbrev-ref", "HEAD")).Trim()
                : repository.BaseBranch;
            return this.worktrees[repository.RunId] = new RunWorktree(path, $"agentflow/{name}", commit, baseBranch);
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
        var head = await PositionAsync(step.Worktree, cancellationToken);
        var files = step.MayWrite ? null : await StateAsync(step.Worktree, cancellationToken);
        var home = Path.Combine(this.options.HomeRoot, step.Harness.ToLowerInvariant());
        Directory.CreateDirectory(home, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var watch = Stopwatch.StartNew();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(this.options.StepTimeoutMinutes));
        (int ExitCode, string Output, string Error) result;
        try
        {
            result = await this.RunIsolatedAsync(
                harness.Command, command.Arguments, step.Worktree, step.MayWrite, home, command.StandardInput,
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

        if (head != await PositionAsync(step.Worktree, cancellationToken))
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' moved the branch; only the system commits.");
        }

        if (files is not null && files != await StateAsync(step.Worktree, cancellationToken))
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' changed files although this step only reads.");
        }

        var answer = command.ReadAnswer(result.Output);
        return answer.Length > 0 ? answer : throw new InvalidOperationException($"The coding agent '{step.Harness}' gave no answer.");
    }

    public async Task<string> HeadAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        (await GitAsync(worktree.Path, cancellationToken, "rev-parse", "HEAD")).Trim();

    public async Task<CommandResult> RunCommandsAsync(RunWorktree worktree, IReadOnlyList<string> commands, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(this.options.StepTimeoutMinutes));
        foreach (var command in commands)
        {
            try
            {
                // The commands run code an agent wrote, so they get no more than it.
                var (code, output, error) = await this.RunIsolatedAsync(
                    "/bin/sh", ["-c", command], worktree, mayWrite: true, home: null, input: null, BasicEnvironment, timeout.Token);
                if (code != 0)
                {
                    return new CommandResult(false, $"`{command}` ended with code {code}:\n{Tail(output + "\n" + error, 6000)}");
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new CommandResult(false, $"`{command}` was stopped after {this.options.StepTimeoutMinutes} minutes.");
            }
        }

        return new CommandResult(true, string.Empty);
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

    private async Task<(int ExitCode, string Output, string Error)> RunIsolatedAsync(
        string program, IReadOnlyList<string> arguments, RunWorktree worktree, bool mayWrite, string? home, string? input,
        IReadOnlyList<string> environment, CancellationToken cancellationToken)
    {
        if (!this.options.UseBubblewrap)
        {
            return await RunProcessAsync(program, arguments, worktree.Path, input, environment, cancellationToken, home ?? "/nonexistent");
        }

        var git = (await GitAsync(worktree.Path, cancellationToken, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim();
        var wrapped = Bubblewrap.Wrap(
            program, arguments, worktree.Path, mayWrite, git, home, [.. this.options.ReadOnlyPaths, .. ProgramDirectory(program)]);
        return await RunProcessAsync(Bubblewrap.Program, wrapped, worktree.Path, input, environment, cancellationToken);
    }

    /// <summary>A program below /home would be gone in the sandbox.</summary>
    private static string[] ProgramDirectory(string program) =>
        program.StartsWith("/home/", StringComparison.Ordinal) || program.StartsWith("/tmp/", StringComparison.Ordinal)
            ? [Path.GetDirectoryName(program)!]
            : [];

    /// <summary>Branch and commit; only the system moves them.</summary>
    private static async Task<string> PositionAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        await GitAsync(worktree.Path, cancellationToken, "symbolic-ref", "-q", "HEAD")
        + await GitAsync(worktree.Path, cancellationToken, "rev-parse", "HEAD");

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

    internal static Task<string> GitAsync(string directory, CancellationToken cancellationToken, params string[] arguments) =>
        GitAsync(directory, null, cancellationToken, arguments);

    /// <param name="secrets">Extra variables, such as a token; never on the command line, where others could read it.</param>
    internal static async Task<string> GitAsync(
        string directory, IReadOnlyDictionary<string, string>? secrets, CancellationToken cancellationToken, params string[] arguments)
    {
        var (code, output, error) = await RunProcessAsync("git", arguments, directory, null, BasicEnvironment, cancellationToken, secrets: secrets);
        return code == 0 ? output : throw new InvalidOperationException($"git {arguments[0]} failed: {Tail(error)}");
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(
        string program, IEnumerable<string> arguments, string directory, string? input, IEnumerable<string> environment, CancellationToken cancellationToken,
        string? home = null, IReadOnlyDictionary<string, string>? secrets = null)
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

        if (home is not null)
        {
            start.Environment["HOME"] = home;
        }

        foreach (var (name, value) in secrets ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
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

    private static string Tail(string text, int length = 500)
    {
        text = text.Trim();
        return text.Length > length ? "…" + text[^length..] : text;
    }
}
