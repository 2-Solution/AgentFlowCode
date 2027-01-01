namespace AgentFlowCode.UnitTests.TestDoubles;

using System.Text.RegularExpressions;
using AgentFlowCode.Application.WorkflowDerivation;

/// <summary>
/// In-memory implementation of <see cref="IRepoFileAccess"/> backed by a
/// dictionary of repository-relative paths and their text content (unit
/// fixture for the repo workflow scanner, ADR 0020).
/// </summary>
public sealed partial class FakeRepoFileAccess : IRepoFileAccess
{
    private readonly IReadOnlyDictionary<string, string> files;

    public FakeRepoFileAccess(IReadOnlyDictionary<string, string> files) => this.files = files;

    public bool DirectoryExists(string relativePath)
    {
        var prefix = Normalize(relativePath) + "/";
        return Normalize(relativePath).Length == 0
            || this.files.Keys.Any(key => key.StartsWith(prefix, StringComparison.Ordinal));
    }

    public IReadOnlyList<string> ListDirectories(string relativePath)
    {
        var prefix = Normalize(relativePath);
        var directories = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var key in this.files.Keys)
        {
            var remainder = key.Length > prefix.Length && key.StartsWith(prefix + "/", StringComparison.Ordinal)
                ? key[(prefix.Length + 1)..]
                : null;
            if (remainder is { Length: > 0 } rest)
            {
                directories.Add(rest.Split('/')[0]);
            }
        }

        return [.. directories];
    }

    public IReadOnlyList<string> ListFiles(string relativePath, string searchPattern, bool allDirectories)
    {
        var prefix = Normalize(relativePath);
        var pattern = RegexFromWildcard(searchPattern);
        var matches = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var key in this.files.Keys)
        {
            if (!key.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                continue;
            }

            var remainder = key[(prefix.Length + 1)..];
            var segments = remainder.Split('/');
            if (!allDirectories && segments.Length > 1)
            {
                continue;
            }

            if (pattern.IsMatch(segments[^1]))
            {
                matches.Add(remainder);
            }
        }

        return [.. matches];
    }

    public string? ReadTextFile(string relativePath) =>
        this.files.TryGetValue(Normalize(relativePath), out var text) ? text : null;

    private static string Normalize(string path) => path.Trim().Replace('\\', '/').Trim('/');

    private static Regex RegexFromWildcard(string pattern)
    {
        var escaped = Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".");
        return new Regex($"^{escaped}$", RegexOptions.IgnoreCase);
    }
}
