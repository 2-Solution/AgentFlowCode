namespace AgentFlowCode.Infrastructure.Agents;

/// <summary>
/// Puts a program into a sandbox of its own (bubblewrap): the system is
/// read-only, every home directory and /run (docker socket, user session) is
/// gone, and only the worktree can be written. The git directory of the
/// repository stays readable, so an agent can look but not commit or push.
/// </summary>
internal static class Bubblewrap
{
    public const string Program = "/usr/bin/bwrap";

    /// <param name="program">Program to run.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="worktree">Directory of the run.</param>
    /// <param name="mayWrite">False makes the worktree read-only, too.</param>
    /// <param name="gitDirectory">Git directory of the repository.</param>
    /// <param name="home">Home directory of the program; null for an empty one.</param>
    /// <param name="readOnly">Directories the program needs, such as its installation.</param>
    public static IReadOnlyList<string> Wrap(
        string program, IEnumerable<string> arguments, string worktree, bool mayWrite, string gitDirectory, string? home, IEnumerable<string> readOnly)
    {
        var all = new List<string>
        {
            "--die-with-parent", "--unshare-pid", "--unshare-ipc", "--new-session",
            "--ro-bind", "/", "/", "--dev", "/dev", "--proc", "/proc",
            "--tmpfs", "/home", "--tmpfs", "/root", "--tmpfs", "/run", "--tmpfs", "/tmp",
            // Name resolution lives below /run on systemd machines.
            "--ro-bind-try", "/run/systemd/resolve", "/run/systemd/resolve",
        };
        foreach (var path in readOnly.Append(gitDirectory))
        {
            all.AddRange(["--ro-bind", path, path]);
        }

        all.AddRange([mayWrite ? "--bind" : "--ro-bind", worktree, worktree]);
        // The link of the worktree to its repository is not the agent's to change.
        all.AddRange(["--ro-bind", Path.Combine(worktree, ".git"), Path.Combine(worktree, ".git")]);
        all.AddRange(home is null ? ["--tmpfs", "/home/agent"] : ["--bind", home, "/home/agent"]);
        all.AddRange(["--setenv", "HOME", "/home/agent", "--chdir", worktree, "--", program, .. arguments]);
        return all;
    }
}
