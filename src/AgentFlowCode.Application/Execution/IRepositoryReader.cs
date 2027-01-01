namespace AgentFlowCode.Application.Execution;

/// <summary>Looks at a repository without a run, for the pages that set it up (ADR 0058).</summary>
public interface IRepositoryReader
{
    /// <summary>Null when it answers and has the branch, else "unreachable" or "no_branch".</summary>
    Task<string?> ProblemAsync(RunRepository repository, CancellationToken cancellationToken);

    /// <summary>Its files, to read only; gone with <see cref="IDisposable.Dispose"/>.</summary>
    Task<RepositoryFiles> FilesAsync(RunRepository repository, CancellationToken cancellationToken);
}

/// <param name="directory">Where the files are.</param>
/// <param name="copy">Directory made for this reading alone, which goes again.</param>
public sealed class RepositoryFiles(string directory, string? copy = null) : IDisposable
{
    public string Directory => directory;

    public void Dispose()
    {
        if (copy is not null && System.IO.Directory.Exists(copy))
        {
            System.IO.Directory.Delete(copy, recursive: true);
        }
    }
}
