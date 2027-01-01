namespace AgentFlowCode.Application.Execution;

/// <summary>A branch as the repository has it now.</summary>
/// <param name="Ahead">Commits the branch work starts from does not have.</param>
/// <param name="Behind">Commits of that branch which are missing here.</param>
public sealed record RepositoryBranch(string Name, string Commit, string Subject, string Author, DateTimeOffset At, int Ahead, int Behind)
{
    /// <summary>The branch work starts from.</summary>
    public bool IsDefault { get; init; }

    /// <summary>False while only the run that works on it has it.</summary>
    public bool IsPushed { get; init; } = true;

    /// <summary>The branch of a run.</summary>
    public static string Of(Guid runId) => $"agentflow/{runId.ToString("N")[..12]}";
}

/// <summary>Shows the branches of a repository (ADR 0061).</summary>
public interface IRepositoryBranches
{
    /// <param name="runs">Runs that still work: their branches are shown before they are pushed.</param>
    /// <exception cref="InvalidOperationException">Why they cannot be read.</exception>
    Task<IReadOnlyList<RepositoryBranch>> ListAsync(RunRepository repository, IReadOnlyCollection<Guid> runs, CancellationToken cancellationToken);
}
