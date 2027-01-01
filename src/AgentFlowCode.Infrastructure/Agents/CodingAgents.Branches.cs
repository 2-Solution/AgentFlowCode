namespace AgentFlowCode.Infrastructure.Agents;

using System.Collections.Concurrent;
using System.Globalization;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;

/// <summary>The branches of a repository, read from the copy the runs start from (ADR 0061).</summary>
public sealed partial class CodingAgents
{
    private const string Local = "refs/heads/";
    private const string Copied = "refs/source/heads/";

    /// <summary>Many pages may look at once; the server of the repository is asked once in this time.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(25);

    private readonly ConcurrentDictionary<string, (DateTimeOffset Since, Task<string> Branch)> updates = new();

    public async Task<IReadOnlyList<RepositoryBranch>> ListAsync(RunRepository repository, IReadOnlyCollection<Guid> runs, CancellationToken cancellationToken)
    {
        if (repository.Source == RepositorySourceType.LocalGit)
        {
            var path = LocalRepositories.PathOf(repository.Repository, this.options.LocalRoot);
            await RequireRepositoryAsync(path, cancellationToken);
            var current = string.IsNullOrWhiteSpace(repository.BaseBranch) ? (await GitAsync(path, cancellationToken, "symbolic-ref", "-q", "--short", "HEAD")).Trim() : repository.BaseBranch.Trim();
            return Sorted([.. await ReadBranchesAsync(path, Local, current, null, cancellationToken), .. await this.UnpushedAsync(this.SourceOf(path), current, runs, cancellationToken)]);
        }

        if (!Path.IsPathFullyQualified(this.options.WorktreeRoot))
        {
            throw new InvalidOperationException("CodingAgents:WorktreeRoot must be a full path.");
        }

        var source = this.SourceOf(repository.Repository);
        string branch;
        try
        {
            branch = await this.UpToDateAsync(source, repository).WaitAsync(Patience, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("The repository is being copied for the first time. Its branches appear when that is done.");
        }

        return Sorted([.. await ReadBranchesAsync(source, Copied, branch, null, cancellationToken), .. await this.UnpushedAsync(source, branch, runs, cancellationToken)]);
    }

    /// <summary>Goes on when the page that asked is closed: the first copy of a large repository takes minutes.</summary>
    private Task<string> UpToDateAsync(string source, RunRepository repository)
    {
        var now = DateTimeOffset.UtcNow;
        var key = $"{source}|{repository.BaseBranch}|{repository.TokenEnvVar}";
        return this.updates.AddOrUpdate(
            key,
            _ => (now, Task.Run(RefreshAsync)),
            (_, known) => !known.Branch.IsCompleted || now - known.Since < Fresh ? known : (now, Task.Run(RefreshAsync))).Branch;

        async Task<string> RefreshAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            var turn = this.sources.GetOrAdd(source, _ => new SemaphoreSlim(1, 1));
            await turn.WaitAsync(timeout.Token);
            try
            {
                Directory.CreateDirectory(this.CopyRoot);
                return await this.UpdateAsync(source, repository, timeout.Token);
            }
            finally
            {
                turn.Release();
            }
        }
    }

    /// <summary>What runs work on right now is in their own copies until it is pushed.</summary>
    private async Task<List<RepositoryBranch>> UnpushedAsync(string source, string branch, IReadOnlyCollection<Guid> runs, CancellationToken cancellationToken)
    {
        var found = new List<RepositoryBranch>();
        foreach (var name in runs.Select(RepositoryBranch.Of))
        {
            var clone = Path.Combine(this.CopyRoot, name.Split('/')[1] + ".git");
            if (Directory.Exists(clone) && (await GitAsync(clone, cancellationToken, "config", "--default", string.Empty, "--get", "remote.origin.url")).Trim() == source)
            {
                found.AddRange((await ReadBranchesAsync(clone, Copied, branch, Local + name, cancellationToken)).Select(b => b with { IsPushed = false }));
            }
        }

        return found;
    }

    /// <param name="only">Reads this reference instead of all below <paramref name="prefix"/>.</param>
    private static async Task<List<RepositoryBranch>> ReadBranchesAsync(string directory, string prefix, string branch, string? only, CancellationToken cancellationToken)
    {
        var start = prefix + branch;
        var hasStart = (await GitAsync(directory, cancellationToken, "for-each-ref", "--format=%(refname)", start)).Split('\n').Contains(start);
        var lines = await GitAsync(
            directory, cancellationToken, "for-each-ref",
            "--format=%(refname)%00%(objectname)%00%(authorname)%00%(committerdate:iso-strict)%00%(contents:subject)%00" + (hasStart ? $"%(ahead-behind:{start})" : "0 0"), only ?? prefix);
        return [.. lines.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\0')).Where(p => p.Length == 6).Select(p =>
        {
            var name = p[0][(only is null ? prefix : Local).Length..];
            var counts = p[5].Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
            return new RepositoryBranch(name, p[1], p[4], p[2], DateTimeOffset.Parse(p[3], CultureInfo.InvariantCulture), counts[0], counts[1]) { IsDefault = name == branch };
        })];
    }

    /// <summary>The branch everything starts from first, then what moved last. A pushed branch counts more than its copy.</summary>
    private static List<RepositoryBranch> Sorted(IEnumerable<RepositoryBranch> branches) =>
        [.. branches.GroupBy(b => b.Name).Select(g => g.MaxBy(b => b.IsPushed)!).OrderByDescending(b => b.IsDefault).ThenByDescending(b => b.At).ThenBy(b => b.Name, StringComparer.Ordinal)];
}
