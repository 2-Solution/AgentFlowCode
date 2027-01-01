namespace AgentFlowCode.Infrastructure.Agents;

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Keeps the runs in the container of the agents apart (ADR 0050). Each
/// directory of a run has a group number of its own, derived from its name.
/// Git's side writes it into the access list of the directory; the container
/// gives it to the programs of that run. No such group exists in the system.
/// </summary>
internal static class RunGate
{
    public const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>The group that may enter and read; the next number may write, too.</summary>
    public static int ReadGroup(string directory)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
        return 1_000_000_000 + (2 * (int)(BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(name))) % 500_000_000));
    }

    public static int WriteGroup(string directory) => ReadGroup(directory) + 1;

    /// <summary>Temporary files of the programs in a worktree, next to it.</summary>
    public static string Temporary(string worktree) => Path.TrimEndingDirectorySeparator(worktree) + ".tmp";

    /// <summary>
    /// Nobody but us lists or changes a root, and what lies in it is closed
    /// until <see cref="OpenAsync"/>: also what an older version left open.
    /// </summary>
    /// <returns>What could not be closed, because it is not ours.</returns>
    public static IReadOnlyList<string> Close(string root)
    {
        // The group of the worktrees goes on to what is created below.
        var inherit = File.GetUnixFileMode(root) & UnixFileMode.SetGroup;
        File.SetUnixFileMode(root, inherit | Owner | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        var foreign = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(root).Where(d => new DirectoryInfo(d).LinkTarget is null))
        {
            try
            {
                File.SetUnixFileMode(directory, inherit | Owner);
            }
            catch (UnauthorizedAccessException)
            {
                foreign.Add(directory);
            }
        }

        return foreign;
    }

    /// <param name="read">Group that may enter and read.</param>
    /// <param name="write">Group that may write as well, or null.</param>
    public static async Task OpenAsync(string directory, int? read, int? write, CancellationToken cancellationToken)
    {
        var list = "u::rwx,g::---,o::---,m::rwx" + (read is null ? string.Empty : $",g:{read}:r-x") + (write is null ? string.Empty : $",g:{write}:rwx");
        var (code, _, error) = await ProcessRunner.RunAsync(
            "setfacl", ["--set", list, "--", directory], "/", null, LocalAgentProcesses.BasicEnvironment, cancellationToken);
        if (code != 0)
        {
            throw new InvalidOperationException($"The directory of the run could not be closed to other runs: {error.Trim()}");
        }
    }
}
