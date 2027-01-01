namespace AgentFlowCode.Infrastructure.Agents;

using System.Text;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;

/// <summary>
/// Where the code of a repository comes from, and what git needs to get it. The
/// side that does the work asks for this and never for a connection or its token
/// (ADR 0058).
/// </summary>
public interface IGitRemotes
{
    Task<GitRemote> FindAsync(RunRepository repository, CancellationToken cancellationToken);
}

/// <param name="Url">Address for git; never with a credential in it.</param>
/// <param name="Variables">Settings with the credential, for the environment of git alone.</param>
/// <param name="Secrets">Directory with a key, removed afterwards.</param>
public sealed record GitRemote(string Url, IReadOnlyDictionary<string, string> Variables, string? Secrets = null) : IDisposable
{
    private const string Patience = "60";

    public void Dispose()
    {
        if (this.Secrets is not null && Directory.Exists(this.Secrets))
        {
            Directory.Delete(this.Secrets, recursive: true);
        }
    }

    /// <summary>An address on http or https.</summary>
    /// <param name="authorization">Value of the header; null for a repository everybody may read.</param>
    public static GitRemote OverHttp(string url, string? authorization)
    {
        var variables = Base();
        if (authorization is not null)
        {
            // The header would follow a redirect to wherever it leads.
            (string, string)[] settings = [("http.followRedirects", "false"), ("credential.helper", string.Empty), ($"http.{new Uri(url).GetLeftPart(UriPartial.Authority)}/.extraHeader", "Authorization: " + authorization)];
            variables["GIT_CONFIG_COUNT"] = settings.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var (i, (key, value)) in settings.Index())
            {
                (variables[$"GIT_CONFIG_KEY_{i}"], variables[$"GIT_CONFIG_VALUE_{i}"]) = (key, value);
            }
        }

        return new GitRemote(url, variables);
    }

    public static string Basic(string user, string password) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));

    /// <summary>An address on ssh. The first key a server shows is kept; another one later is refused.</summary>
    /// <param name="key">The private key, or null for the one of the server.</param>
    /// <param name="stateDirectory">Keeps the known servers.</param>
    public static GitRemote OverSsh(string url, string? key, string stateDirectory)
    {
        var directory = Directory.CreateTempSubdirectory("afc-ssh-").FullName; // For this user alone.
        Directory.CreateDirectory(stateDirectory);
        var lines = new List<string>
        {
            "Host *", "BatchMode yes", "ConnectTimeout 15", "ServerAliveInterval 30", "StrictHostKeyChecking accept-new", $"UserKnownHostsFile \"{Path.Combine(stateDirectory, "known_hosts")}\"",
        };
        if (key is not null)
        {
            var file = Path.Combine(directory, "key");
            using (var stream = new FileStream(file, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
            {
                stream.Write(Encoding.UTF8.GetBytes(key.Replace("\\n", "\n", StringComparison.Ordinal).ReplaceLineEndings("\n").Trim() + "\n"));
            }

            lines.AddRange([$"IdentityFile \"{file}\"", "IdentitiesOnly yes"]);
        }

        var config = Path.Combine(directory, "config");
        File.WriteAllLines(config, lines);
        return new GitRemote(url, new Dictionary<string, string>(Base()) { ["GIT_SSH_COMMAND"] = $"ssh -F '{config}'" }, directory);
    }

    /// <summary>A server that sends nothing for a minute has stopped.</summary>
    private static Dictionary<string, string> Base() => new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_HTTP_LOW_SPEED_LIMIT"] = "1", ["GIT_HTTP_LOW_SPEED_TIME"] = Patience,
    };
}

/// <summary>Repositories on the server itself, below the one directory that is meant for them (ADR 0015).</summary>
internal static class LocalRepositories
{
    /// <summary>The full path; without a root the location is one already.</summary>
    public static string PathOf(string location, string root)
    {
        if (root.Length == 0)
        {
            return location;
        }

        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var text = location.Trim();
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(IsBelow(text, top) ? text : Path.Combine(top, text.Trim('/'))));
        var target = Directory.Exists(full) ? new DirectoryInfo(full).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full : full;
        return IsBelow(full, top) && IsBelow(target, top) ? full
            : throw new InvalidOperationException($"'{location}' is not below the directory for repositories of the server.");
    }

    private static bool IsBelow(string path, string top) => path.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
