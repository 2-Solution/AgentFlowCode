namespace AgentFlowCode.Infrastructure.Agents;

using System.Globalization;

/// <summary>
/// What steps leave behind in the container of the agents, where all runs share /tmp, /dev/shm and
/// the ports (ADR 0076). As soon as no step is at work it goes: programs that were left running, and the
/// files of everybody who has no program any more. With one place per runner nothing is shared then.
/// </summary>
internal sealed class AgentSweep(CodingAgentOptions options) : IDisposable
{
    private const int SigKill = 9;
    private readonly SemaphoreSlim turn = new(1, 1);
    private int steps;

    public void Dispose() => this.turn.Dispose();

    public async Task<ProcessResult> DuringAsync(Func<Task<ProcessResult>> step, CancellationToken cancellationToken)
    {
        await this.turn.WaitAsync(cancellationToken);
        this.steps++;
        this.turn.Release();
        try
        {
            return await step();
        }
        finally
        {
            await this.turn.WaitAsync(CancellationToken.None);
            try
            {
                if (--this.steps == 0)
                {
                    await this.SweepAsync();
                }
            }
            finally
            {
                this.turn.Release();
            }
        }
    }

    private async Task SweepAsync()
    {
        var users = options.Harnesses.Values.Select(h => h.UserId).Append(options.CheckUserId).OfType<int>().ToHashSet();
        // Ending one hands its children to the first process, so look again.
        for (var i = 0; i < 20 && Orphans(Programs(), users) is { Count: > 0 } orphans; i++)
        {
            orphans.ForEach(o => _ = ProcessRunner.Kill(o, SigKill));
            await Task.Delay(50);
        }

        // Somebody may be signing an agent in.
        foreach (var user in users.Except(Programs().Select(p => p.User)))
        {
            await ProcessRunner.RunAsync(
                "/usr/bin/setpriv",
                [$"--reuid={user}", $"--regid={user}", "--clear-groups", "--no-new-privs", "/usr/bin/find", "/tmp", "/dev/shm", "-mindepth", "1", "-user", user.ToString(CultureInfo.InvariantCulture), "-delete"],
                "/", null, [], CancellationToken.None);
        }
    }

    /// <summary>Programs whose step is over: nobody waits for them but the first process.</summary>
    internal static List<int> Orphans(IEnumerable<(int Id, int Parent, int User)> programs, IReadOnlySet<int> users) =>
        [.. programs.Where(p => p.Parent == 1 && p.Id != 1 && users.Contains(p.User)).Select(p => p.Id)];

    private static List<(int Id, int Parent, int User)> Programs()
    {
        var found = new List<(int, int, int)>();
        foreach (var directory in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(directory), out var id))
            {
                continue;
            }

            try
            {
                var lines = File.ReadAllLines(Path.Combine(directory, "status"));
                int Number(string name) => int.Parse(lines.First(l => l.StartsWith(name, StringComparison.Ordinal)).Split('\t', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture);
                if (!lines.Any(l => l.StartsWith("State:\tZ", StringComparison.Ordinal)))
                {
                    found.Add((id, Number("PPid:"), Number("Uid:")));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It has just ended.
            }
        }

        return found;
    }
}
