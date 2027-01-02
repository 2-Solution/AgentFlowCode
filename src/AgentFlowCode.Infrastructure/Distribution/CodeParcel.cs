namespace AgentFlowCode.Infrastructure.Distribution;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Infrastructure.Agents;

/// <summary>
/// Carries the files of a run to another machine and back, as a git bundle: with
/// the history an agent reads, and only what the other side does not have yet.
/// </summary>
internal static class CodeParcel
{
    private const string Refs = "refs/agentflow-parcel/";

    /// <summary>A commit with everything that lies in the worktree and is not ignored; branch and index stay as they are.</summary>
    public static Task<string> SnapshotAsync(string gitDirectory, string worktree, CancellationToken cancellationToken) =>
        WithIndexAsync(gitDirectory, worktree, cancellationToken, async git =>
        {
            await git(["add", "-A"]);
            var tree = (await git(["write-tree"])).Trim();
            // The name makes it a commit of its own, so there is always something to send.
            return (await git(["-c", "user.name=AgentFlowCode", "-c", "user.email=agentflowcode@localhost", "commit-tree", tree, "-p", "HEAD", "-m", Guid.NewGuid().ToString("N")])).Trim();
        });

    /// <param name="have">Commits the other side named; those this side does not know are left out.</param>
    public static async Task PackAsync(string repository, string state, IEnumerable<string> have, string file, CancellationToken cancellationToken)
    {
        var known = new List<string>();
        foreach (var commit in have.Where(IsCommit))
        {
            if ((await ProcessRunner.RunAsync("git", ["cat-file", "-e", commit + "^{commit}"], repository, null, LocalAgentProcesses.BasicEnvironment, cancellationToken)).ExitCode == 0)
            {
                known.Add("^" + commit);
            }
        }

        var name = Refs + Guid.NewGuid().ToString("N");
        await CodingAgents.GitAsync(repository, cancellationToken, "update-ref", name, state);
        try
        {
            await CodingAgents.GitAsync(repository, cancellationToken, ["bundle", "create", "-q", file, name, .. known]);
        }
        finally
        {
            await CodingAgents.GitAsync(repository, CancellationToken.None, "update-ref", "-d", name);
        }
    }

    /// <summary>Takes the commits in; nothing is checked out.</summary>
    public static async Task UnpackAsync(string repository, string file, string state, CancellationToken cancellationToken)
    {
        if (!IsCommit(state))
        {
            throw new InvalidOperationException("This is not a commit.");
        }

        // What the other side made is looked through: no file may lead out of the worktree or into .git.
        await CodingAgents.GitAsync(repository, cancellationToken, "-c", "fetch.fsckObjects=true", "fetch", "-q", "--no-tags", "--", file, $"+{Refs}*:{Refs}*");
        await CodingAgents.GitAsync(repository, cancellationToken, "rev-parse", "--verify", "--end-of-options", state + "^{commit}");
        foreach (var name in (await CodingAgents.GitAsync(repository, cancellationToken, "for-each-ref", "--format=%(refname)", "--points-at", state, Refs)).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            await CodingAgents.GitAsync(repository, cancellationToken, "update-ref", "-d", name);
        }
    }

    /// <summary>Brings the files from one state to another one.</summary>
    public static Task MoveAsync(string gitDirectory, string worktree, string from, string to, CancellationToken cancellationToken) =>
        WithIndexAsync(gitDirectory, worktree, cancellationToken, async git =>
        {
            await git(["read-tree", from]);
            await git(["update-index", "-q", "--refresh"]);
            return await git(["read-tree", "-m", "-u", from, to]);
        });

    public static bool IsCommit(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigitLower);

    /// <summary>Git with an index of its own, so that the one of the worktree stays as it is.</summary>
    private static async Task<string> WithIndexAsync(string gitDirectory, string worktree, CancellationToken cancellationToken, Func<Func<string[], Task<string>>, Task<string>> work)
    {
        var directory = Directory.CreateTempSubdirectory("afc-index-").FullName;
        try
        {
            var index = Path.Combine(directory, "index");
            if (File.Exists(Path.Combine(gitDirectory, "index")))
            {
                File.Copy(Path.Combine(gitDirectory, "index"), index); // Knows which files did not change.
            }

            var variables = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
            return await work(arguments => CodingAgents.GitAsync(
                worktree, variables, cancellationToken, [$"--git-dir={gitDirectory}", $"--work-tree={worktree}", .. arguments]));
        }
        finally
        {
            OwnFiles.DeleteFolder(directory);
        }
    }
}
