namespace AgentFlowCode.Infrastructure.Agents;

using System.Collections.Concurrent;
using System.Diagnostics;
using AgentFlowCode.Application.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Lets coding agents work, each run in its own git worktree (ADR 0034). Git is
/// done here; the programs run where <see cref="IAgentProcesses"/> puts them
/// (ADR 0038). Prompts and answers are never logged.
/// </summary>
public sealed class CodingAgents(IOptions<CodingAgentOptions> options, ILogger<CodingAgents> logger) : ICodingAgents
{
    private readonly CodingAgentOptions options = options.Value;
    private readonly IAgentProcesses processes = options.Value.Socket.Length > 0
        ? new RemoteAgentProcesses(options.Value.Socket)
        : new LocalAgentProcesses(options.Value);
    private readonly SemaphoreSlim gitLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, RunWorktree> worktrees = new();

    public string? WhyUnavailable(string? harness) =>
        !this.options.Enabled ? "coding agents are switched off (CodingAgents:Enabled)."
        : !Path.IsPathFullyQualified(this.options.WorktreeRoot) ? "CodingAgents:WorktreeRoot must be a full path."
        : this.processes.WhyUnavailable(harness);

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
            var baseBranch = string.IsNullOrWhiteSpace(repository.BaseBranch)
                ? (await GitAsync(repository.Repository, cancellationToken, "rev-parse", "--abbrev-ref", "HEAD")).Trim()
                : repository.BaseBranch;
            var start = string.IsNullOrWhiteSpace(repository.BaseBranch) ? "HEAD" : repository.BaseBranch;
            var commit = (await GitAsync(repository.Repository, cancellationToken, "rev-parse", "--verify", "--end-of-options", start + "^{commit}")).Trim();
            var source = this.options.CloneRoot.Length == 0 ? repository.Repository : await this.CloneAsync(repository.Repository, commit, cancellationToken);

            var name = repository.RunId.ToString("N")[..12];
            var path = Path.Combine(this.options.WorktreeRoot, name);
            Directory.CreateDirectory(this.options.WorktreeRoot);
            if (Directory.Exists(path))
            {
                // The run goes on after a restart. What an interrupted step left
                // behind stays; the step that is repeated finds it.
                var common = (await GitAsync(source, cancellationToken, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim();
                return this.worktrees[repository.RunId] = new RunWorktree(
                    path, $"agentflow/{name}", (await GitAsync(source, cancellationToken, "rev-parse", "--verify", $"refs/agentflow-base/{name}")).Trim(), baseBranch)
                {
                    GitDirectory = Path.Combine(common, "worktrees", name),
                };
            }

            await GitAsync(source, cancellationToken, "worktree", "add", "-b", $"agentflow/{name}", path, commit);
            await GitAsync(source, cancellationToken, "update-ref", $"refs/agentflow-base/{name}", commit);
            return this.worktrees[repository.RunId] = new RunWorktree(path, $"agentflow/{name}", commit, baseBranch)
            {
                // Asked before an agent can touch the link in the worktree.
                GitDirectory = (await GitAsync(path, cancellationToken, "rev-parse", "--absolute-git-dir")).Trim(),
            };
        }
        finally
        {
            this.gitLock.Release();
        }
    }

    /// <summary>
    /// A copy of the repository for the runs, so the one of the user stays
    /// untouched and can be mounted read-only. Brings the commit up to date.
    /// </summary>
    private async Task<string> CloneAsync(string repository, string commit, CancellationToken cancellationToken)
    {
        var name = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(repository)))[..16];
        var clone = Path.Combine(this.options.CloneRoot, $"{name}.git");
        if (!Directory.Exists(clone))
        {
            Directory.CreateDirectory(clone);
            await GitAsync(clone, cancellationToken, "init", "-q", "--bare");
        }

        await GitAsync(clone, cancellationToken, "fetch", "-q", "--no-tags", repository, "+HEAD:refs/source/HEAD", "+refs/heads/*:refs/source/heads/*", "+refs/remotes/*:refs/source/remotes/*");
        await GitAsync(clone, cancellationToken, "rev-parse", "--verify", "--end-of-options", commit + "^{commit}");
        return clone;
    }

    public async Task<string> RunAsync(CodingStep step, CancellationToken cancellationToken)
    {
        if (this.WhyUnavailable(step.Harness) is { } reason)
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' cannot run: {reason}");
        }

        var head = await PositionAsync(step.Worktree, cancellationToken);
        var files = step.MayWrite ? null : await StateAsync(step.Worktree, cancellationToken);
        var watch = Stopwatch.StartNew();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(this.options.StepTimeoutMinutes));
        ProcessResult result;
        try
        {
            result = await this.processes.RunAsync(
                new AgentRequest(step.Worktree.Path, await CommonDirectoryAsync(step.Worktree, cancellationToken), step.Harness, step.Prompt, step.MayWrite, step.MayUseShell),
                timeout.Token);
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

        var answer = HarnessCommand.For(step, null).ReadAnswer(result.Output);
        return answer.Length > 0 ? answer : throw new InvalidOperationException($"The coding agent '{step.Harness}' gave no answer.");
    }

    public async Task<string> HeadAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        (await GitAsync(worktree, null, cancellationToken, "rev-parse", "HEAD")).Trim();

    public async Task<CommandResult> RunCommandsAsync(RunWorktree worktree, IReadOnlyList<string> commands, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(this.options.StepTimeoutMinutes));
        foreach (var command in commands)
        {
            var name = command.Contains('\n') ? "The commands" : $"`{command}`";
            try
            {
                // The commands run code an agent wrote, so they get no more than it.
                var (code, output, error) = await this.processes.RunAsync(
                    new AgentRequest(worktree.Path, await CommonDirectoryAsync(worktree, cancellationToken), null, command, MayWrite: true, MayUseShell: true),
                    timeout.Token);
                if (code != 0)
                {
                    return new CommandResult(false, $"{name} ended with code {code}:\n{Tail(output + "\n" + error, 6000)}");
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new CommandResult(false, $"{name}: stopped after {this.options.StepTimeoutMinutes} minutes.");
            }
        }

        return new CommandResult(true, string.Empty);
    }

    public async Task<string> CheckpointAsync(RunWorktree worktree, string message, CancellationToken cancellationToken)
    {
        await GitAsync(worktree, null, cancellationToken, "add", "-A");
        if ((await GitAsync(worktree, null, cancellationToken, "status", "--porcelain")).Length > 0)
        {
            await GitAsync(
                worktree, null, cancellationToken,
                "-c", "user.name=AgentFlowCode", "-c", "user.email=agentflowcode@localhost", "-c", "commit.gpgsign=false",
                "-c", "core.hooksPath=/dev/null", "commit", "-q", "-m", message);
        }

        return await this.ChangesAsync(worktree, cancellationToken);
    }

    public async Task<RunWorktree> OpenPackageAsync(RunWorktree run, int number, CancellationToken cancellationToken)
    {
        var name = $"{Path.GetFileName(run.Path)}-p{number}";
        var package = new RunWorktree(Path.Combine(this.options.WorktreeRoot, name), $"agentflow/{name}", await this.HeadAsync(run, cancellationToken), run.BaseBranch);
        await this.RemovePackageAsync(run, package, cancellationToken); // An interrupted step may have left it.
        await this.gitLock.WaitAsync(cancellationToken);
        try
        {
            await GitAsync(await CommonDirectoryAsync(run, cancellationToken), cancellationToken, "worktree", "add", "-q", "-b", package.Branch, package.Path, package.BaseCommit);
            return package with { GitDirectory = (await GitAsync(package.Path, cancellationToken, "rev-parse", "--absolute-git-dir")).Trim() };
        }
        finally
        {
            this.gitLock.Release();
        }
    }

    public async Task<bool> TakeOverAsync(RunWorktree run, RunWorktree package, string title, CancellationToken cancellationToken)
    {
        try
        {
            await GitAsync(
                run, null, cancellationToken,
                "-c", "user.name=AgentFlowCode", "-c", "user.email=agentflowcode@localhost", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=/dev/null",
                "merge", "-q", "--no-ff", "-m", $"Work package: {title.ReplaceLineEndings(" ")}", package.Branch);
            return true;
        }
        catch (InvalidOperationException) when (!cancellationToken.IsCancellationRequested)
        {
            if ((await GitAsync(run, null, cancellationToken, "diff", "--name-only", "--diff-filter=U")).Trim().Length == 0)
            {
                throw;
            }

            await GitAsync(run, null, cancellationToken, "merge", "--abort");
            return false;
        }
    }

    public async Task RemovePackageAsync(RunWorktree run, RunWorktree package, CancellationToken cancellationToken)
    {
        await this.gitLock.WaitAsync(cancellationToken);
        try
        {
            var common = await CommonDirectoryAsync(run, cancellationToken);
            if (Directory.Exists(package.Path))
            {
                await GitAsync(common, cancellationToken, "worktree", "remove", "--force", package.Path);
            }

            if ((await GitAsync(common, cancellationToken, "branch", "--list", package.Branch)).Trim().Length > 0)
            {
                await GitAsync(common, cancellationToken, "branch", "-q", "-D", package.Branch);
            }
        }
        finally
        {
            this.gitLock.Release();
        }
    }

    public async Task<IReadOnlyList<AgentSignIn>> SignInsAsync(CancellationToken cancellationToken)
    {
        string[] all = [CodingHarness.Claude, CodingHarness.Codex, CodingHarness.Copilot];
        var signedIn = this.WhyUnavailable(null) is null ? await this.processes.SignInsAsync(cancellationToken) : new Dictionary<string, string>();
        return [.. all.Select(h => this.WhyUnavailable(h) is { } problem ? new AgentSignIn(h, problem, null) : new AgentSignIn(h, null, signedIn.GetValueOrDefault(h)))];
    }

    public async Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        [.. (await GitAsync(worktree, null, cancellationToken, "-c", "core.quotePath=false", "diff", "--numstat", "--no-renames", worktree.BaseCommit))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 3))
            .Select(f => new ChangedFile(f[2], (int.TryParse(f[0], out var added) ? added : 0) + (int.TryParse(f[1], out var removed) ? removed : 0)))];

    public async Task<string> ChangesAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        (await GitAsync(worktree, null, cancellationToken, "diff", "--stat", worktree.BaseCommit)).TrimEnd();

    private static async Task<string> CommonDirectoryAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        (await GitAsync(worktree, null, cancellationToken, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim();

    /// <summary>Branch and commit; only the system moves them.</summary>
    private static async Task<string> PositionAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        await GitAsync(worktree, null, cancellationToken, "symbolic-ref", "-q", "HEAD")
        + await GitAsync(worktree, null, cancellationToken, "rev-parse", "HEAD");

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
        await GitAsync(worktree, null, cancellationToken, "rev-parse", "HEAD")
        + await GitAsync(worktree, null, cancellationToken, "diff", "HEAD");

    internal static Task<string> GitAsync(string directory, CancellationToken cancellationToken, params string[] arguments) =>
        GitAsync(directory, null, cancellationToken, arguments);

    /// <param name="secrets">Extra variables, such as a token; never on the command line, where others could read it.</param>
    internal static async Task<string> GitAsync(
        string directory, IReadOnlyDictionary<string, string>? secrets, CancellationToken cancellationToken, params string[] arguments)
    {
        var (code, output, error) = await ProcessRunner.RunAsync(
            "git", arguments, directory, null, LocalAgentProcesses.BasicEnvironment, cancellationToken, secrets);
        return code == 0 ? output : throw new InvalidOperationException($"git {arguments.First(a => !a.StartsWith('-'))} failed: {Tail(error)}");
    }

    /// <summary>
    /// Git in a worktree an agent can write. The git directory is named, never
    /// taken from the link in the worktree: an agent could point that at a
    /// repository whose settings start a program of its own.
    /// </summary>
    internal static Task<string> GitAsync(
        RunWorktree worktree, IReadOnlyDictionary<string, string>? secrets, CancellationToken cancellationToken, params string[] arguments) =>
        GitAsync(
            worktree.Path, secrets, cancellationToken,
            worktree.GitDirectory is null ? arguments : [$"--git-dir={worktree.GitDirectory}", $"--work-tree={worktree.Path}", .. arguments]);

    private static string Tail(string text, int length = 500)
    {
        text = text.Trim();
        return text.Length > length ? "…" + text[^length..] : text;
    }
}
