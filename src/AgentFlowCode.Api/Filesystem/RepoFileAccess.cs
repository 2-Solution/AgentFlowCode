namespace AgentFlowCode.Api.Filesystem;

using AgentFlowCode.Application.WorkflowDerivation;
using Microsoft.Extensions.Options;

/// <summary>
/// Implementation of <see cref="IRepoFileAccess"/> over the single
/// allow-listed filesystem root (ADR 0015): the same path rules as the
/// directory picker apply — relative paths only, no '..' segments, and
/// resolution never leaves the root (including through symlinks). Read-only:
/// the implementation never writes (ADR 0020).
/// </summary>
public sealed class RepoFileAccess(IOptions<FilesystemOptions> options) : IRepoFileAccess
{
    private const long MaxFileBytes = 2_000_000;

    public bool DirectoryExists(string relativePath)
    {
        var resolved = this.Resolve(relativePath);
        return resolved is { } && Directory.Exists(resolved.Value.Full);
    }

    public IReadOnlyList<string> ListDirectories(string relativePath)
    {
        var resolved = this.Resolve(relativePath);
        if (resolved is not { } path || !Directory.Exists(path.Full))
        {
            return [];
        }

        return Directory
            .EnumerateDirectories(path.Full)
            .Where(directory => this.IsInsideRoot(directory))
            .Select(directory => new DirectoryInfo(directory).Name)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> ListFiles(string relativePath, string searchPattern, bool allDirectories)
    {
        var resolved = this.Resolve(relativePath);
        if (resolved is not { } path || !Directory.Exists(path.Full))
        {
            return [];
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = allDirectories,
            IgnoreInaccessible = true,
        };

        return Directory
            .EnumerateFiles(path.Full, searchPattern, options)
            .Where(file => this.IsInsideRoot(file))
            .Select(file => Path.GetRelativePath(path.Full, file).Replace('\\', '/'))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string? ReadTextFile(string relativePath)
    {
        var resolved = this.Resolve(relativePath);
        if (resolved is not { } path || !File.Exists(path.Full))
        {
            return null;
        }

        var info = new FileInfo(path.Full);
        if (info.Length > MaxFileBytes)
        {
            return null;
        }

        try
        {
            return File.ReadAllText(path.Full);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private (string Full, string Relative)? Resolve(string? relativePath)
    {
        var root = options.Value.Root;
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
        {
            return null;
        }

        var raw = (relativePath ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (Path.IsPathRooted(raw)
            || raw.Split('/', StringSplitOptions.RemoveEmptyEntries).Contains(".."))
        {
            return null;
        }

        var rootFull = Path.GetFullPath(root);
        var full = raw.Length == 0
            ? rootFull
            : Path.GetFullPath(Path.Combine(rootFull, raw));
        if (full != rootFull && !full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        return (full, raw);
    }

    private bool IsInsideRoot(string path)
    {
        // Symlinks that resolve outside the root are skipped (read-only
        // allow-list, ADR 0015): files and directories behind them are not
        // exposed to the scanner.
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        var link = info.LinkTarget is null ? null : info.ResolveLinkTarget(returnFinalTarget: true);
        return this.WithinRoot(link?.FullName ?? path);
    }

    private bool WithinRoot(string path)
    {
        var rootFull = Path.GetFullPath(options.Value.Root);
        var full = Path.GetFullPath(path);
        return full == rootFull || full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
