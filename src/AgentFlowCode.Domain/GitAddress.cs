namespace AgentFlowCode.Domain;

using System.Text.RegularExpressions;

/// <summary>Tells the address of a git repository from a path on the server (ADR 0058).</summary>
public static partial class GitAddress
{
    /// <summary>https, http or ssh, also as user@host:path. Nothing else: other forms of git start programs.</summary>
    public static bool IsRemote(string? location) => location?.Trim() is { Length: > 0 } text
        && (UserAtHost().IsMatch(text) || (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "ssh" && uri.Host.Length > 0 && !text.Any(char.IsWhiteSpace)));

    /// <summary>A name git takes for a branch, and no option of it.</summary>
    public static bool IsCommit(string? name) => name is { Length: 40 or 64 } && name.All(char.IsAsciiHexDigitLower);

    public static bool IsBranch(string? name) => name is { Length: > 0 and <= 200 } && Branch().IsMatch(name)
        && !name.Contains("..", StringComparison.Ordinal) && !name.Contains("//", StringComparison.Ordinal) && !name.Contains("@{", StringComparison.Ordinal)
        && !name.EndsWith('/') && !name.EndsWith('.') && !name.Split('/').Any(p => p.StartsWith('.') || p.EndsWith(".lock", StringComparison.Ordinal));

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.-]*@[A-Za-z0-9][A-Za-z0-9.-]*:[^\s:-][^\s:]*$")]
    private static partial Regex UserAtHost();

    [GeneratedRegex(@"^[^\s~^:?*\[\\\x00-\x1f\x7f/-][^\s~^:?*\[\\\x00-\x1f\x7f]*$")]
    private static partial Regex Branch();
}
