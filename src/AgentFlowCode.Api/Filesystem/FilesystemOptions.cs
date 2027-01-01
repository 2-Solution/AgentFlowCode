namespace AgentFlowCode.Api.Filesystem;

/// <summary>
/// Configuration for the read-only directory listing service (ADR 0015):
/// the single root directory the API may look into. In the container this
/// is the read-only mounted host repositories directory
/// (compose: ${REPOS_ROOT:-/home/np/github} at /workspace/repos); locally it
/// points at the host checkout directory via appsettings.Development.json.
/// </summary>
public sealed class FilesystemOptions
{
    public const string SectionName = "Filesystem";

    /// <summary>Absolute path of the allowed root directory.</summary>
    public string Root { get; set; } = "/workspace/repos";
}
