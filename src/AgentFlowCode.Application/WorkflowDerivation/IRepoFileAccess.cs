namespace AgentFlowCode.Application.WorkflowDerivation;

/// <summary>
/// Read-only file access to one repository directory below the configured
/// filesystem root (ADR 0015). Application-side port: the heuristic repo
/// scanner (ADR 0020) works against this abstraction, the API provides the
/// implementation that enforces the allow-listed root.
/// </summary>
public interface IRepoFileAccess
{
    /// <summary>True when the directory exists below the root.</summary>
    bool DirectoryExists(string relativePath);

    /// <summary>Immediate subdirectory names of the directory, sorted by name.</summary>
    IReadOnlyList<string> ListDirectories(string relativePath);

    /// <summary>File paths (relative to the repository, using '/' separators) that match the search pattern.</summary>
    IReadOnlyList<string> ListFiles(string relativePath, string searchPattern, bool allDirectories);

    /// <summary>The file's text content, or null when the file does not exist.</summary>
    string? ReadTextFile(string relativePath);
}
