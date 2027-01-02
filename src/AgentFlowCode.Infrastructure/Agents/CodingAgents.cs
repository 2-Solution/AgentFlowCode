namespace AgentFlowCode.Infrastructure.Agents;

using System.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;
using AgentFlowCode.Application.Stores;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Lets coding agents work, each run in its own git worktree (ADR 0034). Git is
/// done here; the programs run where <see cref="IAgentProcesses"/> puts them
/// (ADR 0038). Prompts and answers are never logged.
/// </summary>
public sealed partial class CodingAgents(IOptions<CodingAgentOptions> options, ILogger<CodingAgents> logger, IAgentAccessStore? access = null, IGitRemotes? remotes = null, IAgentProcesses? distributor = null) : ICodingAgents, IRepositoryBranches
{
    private readonly CodingAgentOptions options = options.Value;
    private readonly IAgentProcesses processes = distributor ?? LocalAgentProcesses.BuiltIn(options.Value);
    private readonly SemaphoreSlim gitLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, RunWorktree> worktrees = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> sources = new();
    private bool closed;

    /// <summary>In the container of the agents, where no sandbox hides the other runs.</summary>
    private bool Separate => this.options is { Socket.Length: > 0, CloneRoot.Length: > 0 };

    public string? WhyUnavailable(string? harness) =>
        !this.options.Enabled ? "coding agents are switched off (CodingAgents:Enabled)."
        : !Path.IsPathFullyQualified(this.options.WorktreeRoot) ? "CodingAgents:WorktreeRoot must be a full path."
        : this.processes.WhyUnavailable(harness, harness is null ? null : Task.Run(() => this.ConnectionAsync(harness, CancellationToken.None)).GetAwaiter().GetResult());

    private async Task<AgentConnection?> ConnectionAsync(string harness, CancellationToken cancellationToken) =>
        access is null ? null
        : (await access.ListAsync(cancellationToken)).FirstOrDefault(a => a.Access.Harness.Equals(harness, StringComparison.OrdinalIgnoreCase)) is { Access: not null } found
            ? Connect(found.Access, found.Endpoint) : null;

    private static AgentConnection Connect(AgentAccess access, InferenceSystem? endpoint) =>
        new(access.By, access.Model ?? endpoint?.DefaultModel, endpoint?.BaseUrl, endpoint?.ApiKeyEnvVar);

    public async Task<RunWorktree> OpenWorktreeAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        if (this.WhyUnavailable(null) is { } reason)
        {
            throw new InvalidOperationException($"Work in a repository is not possible: {reason}");
        }

        var name = repository.RunId.ToString("N")[..12];
        var path = Path.Combine(this.options.WorktreeRoot, name);
        var fetched = repository.Source == RepositorySourceType.LocalGit || this.worktrees.ContainsKey(repository.RunId)
            || await this.BaseOfAsync(Path.Combine(this.CopyRoot, $"{name}.git"), path, cancellationToken) is not null
            ? null : await this.FetchAsync(repository, cancellationToken); // May take minutes, so no other run waits for it.
        await this.gitLock.WaitAsync(cancellationToken);
        try
        {
            if (this.worktrees.TryGetValue(repository.RunId, out var known))
            {
                return known;
            }

            Directory.CreateDirectory(this.options.WorktreeRoot);
            this.CloseRoots();
            string baseBranch, commit, source;
            if (repository.Source == RepositorySourceType.LocalGit)
            {
                var local = LocalRepositories.PathOf(repository.Repository, this.options.LocalRoot);
                await RequireRepositoryAsync(local, cancellationToken);
                var start = string.IsNullOrWhiteSpace(repository.BaseBranch) ? "HEAD" : repository.BaseBranch;
                baseBranch = start == "HEAD" ? (await GitAsync(local, cancellationToken, "rev-parse", "--abbrev-ref", "HEAD")).Trim()
                    : GitAddress.IsCommit(start) ? await BranchWithAsync(local, "refs/heads/", start, cancellationToken) : start;
                commit = (await GitAsync(local, cancellationToken, "rev-parse", "--verify", "--end-of-options", start + "^{commit}")).Trim();
                source = this.options.CloneRoot.Length == 0 ? local : await this.CloneForRunAsync(this.SourceOf(local), local, commit, name, path, cancellationToken);
            }
            else
            {
                (baseBranch, commit) = fetched ?? (string.Empty, string.Empty);
                source = await this.CloneForRunAsync(this.SourceOf(repository.Repository), null, commit, name, path, cancellationToken);
                if (fetched is null)
                {
                    baseBranch = await this.BaseOfAsync(source, path, cancellationToken) ?? throw new InvalidOperationException($"The copy of the repository for run {name} is incomplete; start the task again.");
                }
                else
                {
                    await GitAsync(source, cancellationToken, "config", BaseSetting, baseBranch);
                }
            }

            await this.OpenCloneAsync(source, cancellationToken);
            if (Directory.Exists(path))
            {
                // The run goes on after a restart. What an interrupted step left
                // behind stays; the step that is repeated finds it.
                var common = Path.GetFullPath((await GitAsync(source, cancellationToken, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim());
                await this.PrepareTreeAsync(path, cancellationToken);
                return this.worktrees[repository.RunId] = new RunWorktree(
                    path, $"agentflow/{name}", (await GitAsync(source, cancellationToken, "rev-parse", "--verify", BaseRef(name))).Trim(), baseBranch)
                {
                    GitDirectory = Path.Combine(common, "worktrees", name),
                };
            }

            await this.PrepareTreeAsync(path, cancellationToken);
            await GitAsync(source, cancellationToken, "worktree", "add", "-b", $"agentflow/{name}", path, commit);
            await GitAsync(source, cancellationToken, "update-ref", BaseRef(name), commit);
            return this.worktrees[repository.RunId] = new RunWorktree(path, $"agentflow/{name}", commit, baseBranch)
            {
                // Asked before an agent can touch the link in the worktree.
                GitDirectory = Path.GetFullPath((await GitAsync(path, cancellationToken, "rev-parse", "--absolute-git-dir")).Trim()),
            };
        }
        finally
        {
            this.gitLock.Release();
        }
    }

    private const string BaseSetting = "agentflow.base";

    /// <summary>Copies of repositories elsewhere need a place also where the local ones need none.</summary>
    private string CopyRoot => this.options.CloneRoot.Length > 0 ? this.options.CloneRoot : Path.TrimEndingDirectorySeparator(this.options.WorktreeRoot) + "-repositories";

    /// <summary>The copy all runs of a repository start from.</summary>
    private string SourceOf(string repository) =>
        Path.Combine(this.CopyRoot, $"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(repository)))[..16]}-source.git");

    /// <summary>The branch a run started from, when its copy and its worktree are there already.</summary>
    private async Task<string?> BaseOfAsync(string clone, string path, CancellationToken cancellationToken) =>
        Directory.Exists(path) && Directory.Exists(clone) && (await GitAsync(clone, cancellationToken, "for-each-ref", BaseRef(Path.GetFileName(path)))).Length > 0
            ? (await GitAsync(clone, cancellationToken, "config", "--default", string.Empty, "--get", BaseSetting)).Trim() is { Length: > 0 } branch ? branch : null
            : null;

    /// <summary>Brings the copy of a repository elsewhere up to date; the token stays with git and out of the copy.</summary>
    private async Task<(string Branch, string Commit)?> FetchAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        var source = this.SourceOf(repository.Repository);
        var turn = this.sources.GetOrAdd(source, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken);
        try
        {
            var branch = await this.UpdateAsync(source, repository, cancellationToken);
            if (GitAddress.IsCommit(branch))
            {
                return (await BranchWithAsync(source, "refs/source/heads/", branch, cancellationToken), branch);
            }

            var commit = (await GitAsync(source, cancellationToken, "for-each-ref", "--format=%(objectname)", $"refs/source/heads/{branch}")).Trim();
            return commit.Length is 40 or 64 ? (branch, commit) : throw new InvalidOperationException($"The repository has no branch '{branch}'.");
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>A branch that has the commit, the default one before others.</summary>
    private static async Task<string> BranchWithAsync(string repository, string branches, string commit, CancellationToken cancellationToken)
    {
        string found;
        try
        {
            found = await GitAsync(repository, cancellationToken, "for-each-ref", "--contains", commit, "--format=%(refname)", branches);
        }
        catch (InvalidOperationException)
        {
            found = string.Empty; // Git does not know the commit at all.
        }

        var names = found.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => n[branches.Length..]).ToList();
        return names.Find(n => n is "main" or "master") ?? names.FirstOrDefault()
            ?? throw new InvalidOperationException($"No branch of the repository has the commit {commit[..7]}.");
    }

    /// <summary>Fetches every branch; the turn of the copy is taken already.</summary>
    /// <returns>The branch work starts from.</returns>
    private async Task<string> UpdateAsync(string source, RunRepository repository, CancellationToken cancellationToken)
    {
        using var remote = await (remotes ?? throw new InvalidOperationException("Repositories elsewhere are not set up here.")).FindAsync(repository, cancellationToken);
        await PrepareSourceAsync(source, cancellationToken);
        var branch = repository.BaseBranch?.Trim();
        if (string.IsNullOrEmpty(branch))
        {
            const string Mark = "ref: refs/heads/";
            branch = (await GitAsync(source, remote.Variables, cancellationToken, "ls-remote", "--symref", "--", remote.Url, "HEAD")).Split('\n')
                .FirstOrDefault(l => l.StartsWith(Mark, StringComparison.Ordinal))?[Mark.Length..].Split('\t')[0]
                ?? throw new InvalidOperationException("The repository is empty or names no default branch; enter one at the repository of the project.");
        }

        await GitAsync(source, remote.Variables, cancellationToken, "fetch", "-q", "--no-tags", "--prune", "--", remote.Url, "+refs/heads/*:refs/source/heads/*");
        return branch;
    }

    private static async Task PrepareSourceAsync(string source, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(source))
        {
            OwnFiles.CreateFolder(source); // Closed for good: it may hold more than a run should see.
            await GitAsync(source, cancellationToken, "init", "-q", "--bare");
        }
    }

    private static string BaseRef(string name) => $"refs/agentflow-base/{name}";

    /// <summary>Once per start, before the first program runs: every directory is closed until its run is opened.</summary>
    private void CloseRoots()
    {
        if (!this.Separate || this.closed)
        {
            return;
        }

        Directory.CreateDirectory(this.options.CloneRoot);
        foreach (var directory in (string[])[.. RunGate.Close(this.options.WorktreeRoot), .. RunGate.Close(this.options.CloneRoot)])
        {
            logger.LogWarning("{Directory} belongs to another user and stays as it is", directory);
        }

        this.closed = true;
    }

    private Task OpenCloneAsync(string clone, CancellationToken cancellationToken) =>
        this.Separate ? RunGate.OpenAsync(clone, RunGate.ReadGroup(clone), null, cancellationToken) : Task.CompletedTask;

    /// <summary>Makes the directory and lets only the programs of this worktree in, before anything is in it.</summary>
    private async Task PrepareTreeAsync(string path, CancellationToken cancellationToken)
    {
        if (!this.Separate)
        {
            return;
        }

        Directory.CreateDirectory(path);
        await RunGate.OpenAsync(path, RunGate.ReadGroup(path), RunGate.WriteGroup(path), cancellationToken);
        var temporary = Directory.CreateDirectory(RunGate.Temporary(path)).FullName;
        await RunGate.OpenAsync(temporary, null, RunGate.ReadGroup(path), cancellationToken);
    }

    /// <summary>
    /// A copy of the repository for this run alone (ADR 0050): it shows no work
    /// of another run, and the repository of the user stays untouched.
    /// </summary>
    /// <param name="source">Runs never write into this copy. Theirs link to its files, so they cost next to nothing.</param>
    /// <param name="local">Brought into it first; null when that is done.</param>
    private async Task<string> CloneForRunAsync(string source, string? local, string commit, string name, string path, CancellationToken cancellationToken)
    {
        var clone = Path.Combine(this.CopyRoot, $"{name}.git");
        var shared = source.Replace("-source.git", ".git", StringComparison.Ordinal); // Of all runs, up to ADR 0050.
        var adopt = Directory.Exists(Path.Combine(shared, "worktrees", name));
        if (!adopt && Directory.Exists(path) && Directory.Exists(clone)
            && (await GitAsync(clone, cancellationToken, "for-each-ref", BaseRef(name))).Length > 0)
        {
            return clone;
        }

        if (!adopt && Directory.Exists(path) && !Directory.Exists(clone))
        {
            throw new InvalidOperationException($"The worktree '{path}' has no copy of the repository any more; it stays as it is.");
        }

        if (local is not null)
        {
            await PrepareSourceAsync(source, cancellationToken);
            await GitAsync(source, cancellationToken, "fetch", "-q", "--no-tags", local, "+HEAD:refs/source/HEAD", "+refs/heads/*:refs/source/heads/*", "+refs/remotes/*:refs/source/remotes/*");
        }

        await GitAsync(source, cancellationToken, "rev-parse", "--verify", "--end-of-options", commit + "^{commit}");

        if (Directory.Exists(clone))
        {
            OwnFiles.DeleteFolder(clone); // Not finished before a restart.
        }

        OwnFiles.CreateFolder(clone);
        await GitAsync(this.CopyRoot, cancellationToken, "clone", "-q", "--mirror", "--local", source, clone);
        if (adopt)
        {
            await AdoptAsync(shared, clone, name, path, cancellationToken);
        }
        else if (Directory.Exists(path))
        {
            OwnFiles.DeleteFolder(path); // Not finished either: no step ran in it.
        }

        return clone;
    }

    /// <summary>Moves a worktree from the shared copy to the one of its run; its files stay where they are.</summary>
    private static async Task AdoptAsync(string shared, string clone, string name, string path, CancellationToken cancellationToken)
    {
        var old = Path.Combine(shared, "worktrees", name);
        foreach (var package in Directory.GetDirectories(Path.Combine(shared, "worktrees"), $"{name}-p*").Select(Path.GetFileName))
        {
            // The step that made it starts again.
            await GitAsync(shared, cancellationToken, "worktree", "remove", "--force", $"{path}{package![name.Length..]}");
        }

        if (File.Exists(Path.Combine(old, "MERGE_HEAD")))
        {
            await GitAsync(shared, cancellationToken, $"--git-dir={old}", $"--work-tree={path}", "merge", "--abort");
        }

        await GitAsync(clone, cancellationToken, "fetch", "-q", "--no-tags", shared, $"refs/heads/agentflow/{name}:refs/heads/agentflow/{name}", $"{BaseRef(name)}:{BaseRef(name)}");
        var own = Directory.CreateDirectory(Path.Combine(clone, "worktrees", name)).FullName;
        var link = Path.Combine(path, ".git");
        await File.WriteAllTextAsync(Path.Combine(own, "HEAD"), $"ref: refs/heads/agentflow/{name}\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(own, "commondir"), "../..\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(own, "gitdir"), link + "\n", cancellationToken);
        File.Delete(link); // An agent may have made something else of it.
        await File.WriteAllTextAsync(link, $"gitdir: {own}\n", cancellationToken);
        await GitAsync(path, cancellationToken, $"--git-dir={own}", $"--work-tree={path}", "reset", "-q");
        OwnFiles.DeleteFolder(old); // Last: until here it is done again after a restart.
    }

    public async Task<string> RunAsync(CodingStep step, CancellationToken cancellationToken)
    {
        if (this.WhyUnavailable(step.Harness) is { } reason)
        {
            throw new InvalidOperationException($"The coding agent '{step.Harness}' cannot run: {reason}");
        }

        // Looked for here and not where the program starts: that process may not enter
        // the worktree (ADR 0050), so it would see nothing and let the plugin run.
        if (!step.MayUseShell && CodingHarness.OpenCode.Equals(step.Harness, StringComparison.OrdinalIgnoreCase)
            && OpenCodeCommand.PluginIn(step.Worktree.Path) is { } plugin)
        {
            throw new InvalidOperationException(
                $"OpenCode would run the plugins of the repository ('{Path.GetRelativePath(step.Worktree.Path, plugin)}'), and this step may not run programs. Choose another harness or remove them.");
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
                new AgentRequest(step.Worktree.Path, await CommonDirectoryAsync(step.Worktree, cancellationToken), step.Harness, step.Prompt, step.MayWrite, step.MayUseShell,
                    await this.ConnectionAsync(step.Harness, cancellationToken)) { Needs = step.Worktree.Needs, Tools = step.Tools is null ? null : ToolDialog.For(step.Tools) },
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
        timeout.CancelAfter(TimeSpan.FromMinutes(worktree.Minutes ?? this.options.StepTimeoutMinutes));
        var printed = new StringBuilder();
        foreach (var command in commands)
        {
            var name = command.Contains('\n') ? "The commands" : $"`{command}`";
            try
            {
                // The commands run code an agent wrote, so they get no more than it.
                var (code, output, error) = await this.processes.RunAsync(
                    new AgentRequest(worktree.Path, await CommonDirectoryAsync(worktree, cancellationToken), null, command, MayWrite: true, MayUseShell: true) { Needs = worktree.Needs, Keys = worktree.Keys },
                    timeout.Token);
                if (code != 0)
                {
                    return new CommandResult(false, $"{name} ended with code {code}:\n{Tail(output + "\n" + error, 6000)}");
                }

                printed.AppendJoin('\n', output.Trim(), error.Trim()).Append('\n');
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new CommandResult(false, $"{name}: stopped after {worktree.Minutes ?? this.options.StepTimeoutMinutes} minutes.");
            }
        }

        return new CommandResult(true, Tail(printed.ToString(), 20_000));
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
            await this.PrepareTreeAsync(package.Path, cancellationToken);
            await GitAsync(await CommonDirectoryAsync(run, cancellationToken), cancellationToken, "worktree", "add", "-q", "-b", package.Branch, package.Path, package.BaseCommit);
            return package with { GitDirectory = Path.GetFullPath((await GitAsync(package.Path, cancellationToken, "rev-parse", "--absolute-git-dir")).Trim()) };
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
            if (Directory.Exists(Path.Combine(common, "worktrees", Path.GetFileName(package.Path))))
            {
                await GitAsync(common, cancellationToken, "worktree", "remove", "--force", package.Path);
            }

            foreach (var rest in (string[])[package.Path, RunGate.Temporary(package.Path)])
            {
                try
                {
                    OwnFiles.DeleteFolder(rest);
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning("{Directory} could not be removed: {Reason}", rest, e.Message);
                }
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

    public async Task RemoveRunAsync(RunWorktree run, CancellationToken cancellationToken)
    {
        var common = await CommonDirectoryAsync(run, cancellationToken);
        await this.RemovePackageAsync(run, run, cancellationToken);
        if (this.options.CloneRoot.Length > 0 && Path.GetFileName(common) == Path.GetFileName(run.Path) + ".git")
        {
            OwnFiles.DeleteFolder(common); // The copy was made for this run alone.
        }
    }

    public async Task<IReadOnlyList<AgentSignIn>> SignInsAsync(CancellationToken cancellationToken)
    {
        var ways = this.WhyUnavailable(null) is null ? await this.processes.SignInsAsync(cancellationToken) : [];
        var chosen = access is null ? [] : await access.ListAsync(cancellationToken);
        return await Task.WhenAll(CodingHarness.All.Select(async h =>
        {
            var (own, endpoint) = chosen.FirstOrDefault(a => a.Access.Harness == h);
            var there = ways.GetValueOrDefault(h) ?? [];
            var problem = this.WhyUnavailable(h);
            if (problem is null && own is { By: AccessBy.Endpoint })
            {
                problem = await this.processes.ProbeAsync(Connect(own, endpoint), cancellationToken);
            }

            // Without a choice the programs take a key before a subscription.
            var by = own?.By switch
            {
                null => there.LastOrDefault(),
                AccessBy.Endpoint => "own server",
                AccessBy.ApiKey => there.Find(w => w == "API key"),
                _ => there.Find(w => w == "subscription"),
            };
            return new AgentSignIn(h, problem, problem is null ? by : null) { Ways = there, Access = own, Endpoint = endpoint };
        }));
    }

    public async Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        [.. (await GitAsync(worktree, null, cancellationToken, "-c", "core.quotePath=false", "diff", "--numstat", "--no-renames", worktree.BaseCommit))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 3))
            .Select(f => new ChangedFile(f[2], (int.TryParse(f[0], out var added) ? added : 0) + (int.TryParse(f[1], out var removed) ? removed : 0)))];

    public async Task<string> ChangesAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        (await GitAsync(worktree, null, cancellationToken, "diff", "--stat", worktree.BaseCommit)).TrimEnd();

    public async Task<CodeChange?> ChangeOfAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        // Looking must not make one: that is the work of the run.
        if (this.WhyUnavailable(null) is not null || !Directory.Exists(Path.Combine(this.options.WorktreeRoot, repository.RunId.ToString("N")[..12])))
        {
            return null;
        }

        var worktree = await this.OpenWorktreeAsync(repository, cancellationToken);
        // The repository may name programs for its own diffs; none of them is started here.
        return CodeChange.Parse(worktree.Branch, worktree.BaseCommit, await GitAsync(
            worktree, null, cancellationToken, "-c", "core.quotePath=false", "diff", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", worktree.BaseCommit));
    }

    internal static async Task<string> CommonDirectoryAsync(RunWorktree worktree, CancellationToken cancellationToken) =>
        Path.GetFullPath((await GitAsync(worktree, null, cancellationToken, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim());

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
        // Git for Windows would give files other line ends than they have for a runner on Linux.
        var (code, output, error) = await ProcessRunner.RunAsync(
            "git", ["-c", "core.autocrlf=false", .. arguments], directory, null, LocalAgentProcesses.BasicEnvironment, cancellationToken, secrets);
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
