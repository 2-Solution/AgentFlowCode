namespace AgentFlowCode.Infrastructure.Agents;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;
using Microsoft.Extensions.Options;

/// <summary>Looks at a repository for the pages; runs have copies of their own.</summary>
public sealed class RepositoryReader(IGitRemotes remotes, IOptions<CodingAgentOptions> options) : IRepositoryReader
{
    public async Task<string?> ProblemAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var remote = await remotes.FindAsync(repository, patience.Token);
            var branches = await CodingAgents.GitAsync(Path.GetTempPath(), remote.Variables, patience.Token, "ls-remote", "--heads", "--", remote.Url);
            return string.IsNullOrWhiteSpace(repository.BaseBranch)
                || branches.Split('\n').Any(l => l.EndsWith($"\trefs/heads/{repository.BaseBranch.Trim()}", StringComparison.Ordinal)) ? null : "no_branch";
        }
        catch (Exception e) when (e is InvalidOperationException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return "unreachable";
        }
    }

    public async Task<RepositoryFiles> FilesAsync(RunRepository repository, CancellationToken cancellationToken)
    {
        if (repository.Source == RepositorySourceType.LocalGit
            && LocalRepositories.PathOf(repository.Repository, options.Value.LocalRoot) is var path && (!Directory.Exists(path) || !File.Exists(Path.Combine(path, "HEAD"))))
        {
            return new RepositoryFiles(path);
        }

        using var remote = await remotes.FindAsync(repository, cancellationToken);
        var copy = Directory.CreateTempSubdirectory("afc-look-").FullName;
        var name = new string([.. repository.Repository.Trim().TrimEnd('/').Split('/', ':')[^1].Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')]).TrimStart('.');
        name = name.EndsWith(".git", StringComparison.Ordinal) ? name[..^4] : name;
        var files = new RepositoryFiles(Directory.CreateDirectory(Path.Combine(copy, name.Length > 0 ? name : "repository")).FullName, copy);
        try
        {
            // A link in the repository could lead to any file of this server.
            string[] branch = string.IsNullOrWhiteSpace(repository.BaseBranch) ? [] : ["--branch", repository.BaseBranch.Trim()];
            await CodingAgents.GitAsync(
                files.Directory, remote.Variables, cancellationToken,
                ["-c", "core.symlinks=false", "-c", "core.hooksPath=/dev/null", "clone", "-q", "--depth", "1", "--no-tags", "--config", "core.symlinks=false", .. branch, "--", remote.Url, "."]);
            return files;
        }
        catch
        {
            files.Dispose();
            throw;
        }
    }
}
