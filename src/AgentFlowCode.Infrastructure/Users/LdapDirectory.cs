namespace AgentFlowCode.Infrastructure.Users;

using System.Text;
using AgentFlowCode.Application.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Novell.Directory.Ldap;

/// <summary>Configuration section "Authentication:Ldap"; off without a host.</summary>
public sealed class LdapOptions
{
    public const string SectionName = "Authentication:Ldap";

    public string Host { get; set; } = string.Empty;

    /// <summary>636 for LDAPS, 389 with StartTLS.</summary>
    public int Port { get; set; } = 636;

    /// <summary>"Ldaps", "StartTls", or "None" for a test directory: then passwords cross the network unprotected.</summary>
    public string Security { get; set; } = "Ldaps";

    /// <summary>Account that may search; empty searches without signing in.</summary>
    public string BindDn { get; set; } = string.Empty;

    /// <summary>NAME of the environment variable with its password (ADR 0012).</summary>
    public string BindPasswordEnvVar { get; set; } = string.Empty;

    public string SearchBase { get; set; } = string.Empty;

    /// <summary>{0} is the name typed in. Active Directory: (&amp;(objectClass=user)(sAMAccountName={0})).</summary>
    public string UserFilter { get; set; } = "(&(objectClass=person)(uid={0}))";

    public string DisplayNameAttribute { get; set; } = "displayName";

    public string GroupAttribute { get; set; } = "memberOf";

    /// <summary>Distinguished name of the group that may sign in; empty lets everyone in the directory in.</summary>
    public string RequiredGroup { get; set; } = string.Empty;

    public string AdminGroup { get; set; } = string.Empty;
}

/// <summary>Looks the person up, then signs in to the directory as that person.</summary>
public sealed class LdapDirectory(IOptions<LdapOptions> options, ILogger<LdapDirectory> logger) : ILdapDirectory
{
    private readonly LdapOptions options = options.Value;

    public bool IsEnabled => this.options.Host.Length > 0;

    public async Task<DirectoryUser?> CheckAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        // A directory takes an empty password as "anonymous" and says yes.
        if (!this.IsEnabled || userName.Length == 0 || password.Length == 0)
        {
            return null;
        }

        using var connection = await this.ConnectAsync(cancellationToken);
        if (this.options.BindDn.Length > 0)
        {
            await connection.BindAsync(
                this.options.BindDn, Environment.GetEnvironmentVariable(this.options.BindPasswordEnvVar) ?? string.Empty, cancellationToken);
        }

        string[] attributes = [this.options.DisplayNameAttribute, this.options.GroupAttribute];
        var results = await connection.SearchAsync(
            this.options.SearchBase, LdapConnection.ScopeSub, Filter(this.options.UserFilter, userName), attributes, false, cancellationToken);
        var found = new List<LdapEntry>();
        while (await results.HasMoreAsync(cancellationToken))
        {
            try
            {
                found.Add(await results.NextAsync(cancellationToken));
            }
            catch (LdapReferralException)
            {
                // Active Directory points to other servers; the person is here or nowhere.
            }
        }

        if (found.Count != 1)
        {
            return null;
        }

        try
        {
            using var own = await this.ConnectAsync(cancellationToken);
            await own.BindAsync(found[0].Dn, password, cancellationToken);
        }
        catch (LdapException e) when (e.ResultCode == LdapException.InvalidCredentials)
        {
            return null;
        }

        var set = found[0].GetAttributeSet();
        string[] Values(string name) => set.ContainsKey(name) ? set.GetAttribute(name).StringValueArray : [];
        var groups = Values(this.options.GroupAttribute);
        bool In(string group) => group.Length > 0 && groups.Contains(group, StringComparer.OrdinalIgnoreCase);
        if (this.options.RequiredGroup.Length > 0 && !In(this.options.RequiredGroup))
        {
            logger.LogInformation("A user of the directory is not in the group that may sign in");
            return null;
        }

        return new DirectoryUser(
            found[0].Dn.ToLowerInvariant(), userName, Values(this.options.DisplayNameAttribute).FirstOrDefault() ?? userName, In(this.options.AdminGroup));
    }

    /// <summary>Puts a name into the filter so that it stays a name (RFC 4515).</summary>
    internal static string Filter(string filter, string userName)
    {
        var escaped = new StringBuilder();
        foreach (var c in userName)
        {
            escaped.Append(c is '*' or '(' or ')' or '\\' or '\0' ? $"\\{(int)c:x2}" : c.ToString());
        }

        return filter.Replace("{0}", escaped.ToString(), StringComparison.Ordinal);
    }

    private async Task<LdapConnection> ConnectAsync(CancellationToken cancellationToken)
    {
        var security = this.options.Security.ToLowerInvariant();
        if (security is not ("ldaps" or "starttls" or "none"))
        {
            throw new InvalidOperationException("Authentication:Ldap:Security must be Ldaps, StartTls or None.");
        }

        var settings = new LdapConnectionOptions();
        var connection = new LdapConnection(security == "ldaps" ? settings.UseSsl() : settings) { ConnectionTimeout = 10_000 };
        try
        {
            await connection.ConnectAsync(this.options.Host, this.options.Port, cancellationToken);
            if (security == "starttls")
            {
                await connection.StartTlsAsync(cancellationToken);
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
