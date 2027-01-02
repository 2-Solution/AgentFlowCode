namespace AgentFlowCode.Infrastructure.Agents;

using System.Globalization;
using System.Net;

/// <summary>An address agents may reach besides the list that comes with the proxy.</summary>
public sealed record AgentHost(string Scheme, string Host, int Port)
{
    public override string ToString() => $"{this.Scheme} {this.Host} {this.Port.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The host of an address, or null when it is none an agent may ever get.</summary>
    public static AgentHost? Of(string? address) =>
        Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4
            && !IsOwn(uri.IdnHost.ToLowerInvariant()) ? new AgentHost(uri.Scheme, uri.IdnHost.ToLowerInvariant(), uri.Port) : null;

    /// <summary>The machine itself, and the address where clouds keep their credentials.</summary>
    private static bool IsOwn(string host) => host.TrimEnd('.') is "localhost" or "metadata.google.internal" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith('.')
        || host.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-'))
        || (IPAddress.TryParse(host, out var ip) && (IPAddress.IsLoopback(ip) || ip.GetAddressBytes() is [0, ..] or [169, 254, ..] or [>= 224, ..]));
}

/// <summary>
/// The hosts an administrator allowed on the page (ADR 0072). The file is the list:
/// the proxy reads it and nothing else writes it.
/// </summary>
public sealed class AgentHosts(CodingAgentOptions options)
{
    private readonly Lock gate = new();

    /// <summary>False where the network of the agents is not ours to open, such as without containers.</summary>
    public bool IsManaged => options.HostsFile.Length > 0 && Directory.Exists(Path.GetDirectoryName(options.HostsFile));

    public IReadOnlyList<AgentHost> List() => !this.IsManaged || !File.Exists(options.HostsFile) ? [] : [.. File.ReadAllLines(options.HostsFile)
        .Select(l => l.Split(' ')).Where(l => l.Length == 3).Select(l => AgentHost.Of($"{l[0]}://{l[1]}:{l[2]}")).OfType<AgentHost>()];

    public void Allow(AgentHost host) => this.Change(all => all.Contains(host) ? all : [.. all, host]);

    public void Remove(AgentHost host) => this.Change(all => [.. all.Where(h => h != host)]);

    private void Change(Func<IReadOnlyList<AgentHost>, IReadOnlyList<AgentHost>> change)
    {
        if (!this.IsManaged)
        {
            throw new InvalidOperationException("The hosts of the agents are not kept here.");
        }

        lock (this.gate)
        {
            // The proxy must never read half a list.
            var next = options.HostsFile + ".new";
            File.WriteAllLines(next, change(this.List()).Select(h => h.ToString()));
            File.Move(next, options.HostsFile, overwrite: true);
        }
    }
}
