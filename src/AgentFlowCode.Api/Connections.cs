namespace AgentFlowCode.Api;

using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Stages;
using Microsoft.AspNetCore.DataProtection;

/// <summary>What the controllers need around connections (ADR 0055): choosing one, its token, and whether it answers.</summary>
public sealed class Connections(
    IConnectionStore store, IDataProtectionProvider protection, IHttpClientFactory clients, IToolServers toolServers, ILogger<Connections> logger)
{
    private readonly IDataProtector protector = protection.CreateProtector("connection-token");

    /// <summary>Unlocks the stored tokens, and gives what was set up before connections existed one of its own.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await store.AdoptAsync(cancellationToken);
        foreach (var connection in (await store.ListAsync(cancellationToken)).Where(c => c.ProtectedToken is not null))
        {
            try
            {
                Credentials.Keep(connection.Id, this.protector.Unprotect(connection.ProtectedToken!));
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                logger.LogWarning("The token of connection {ConnectionId} cannot be read with the keys of this server; enter it again", connection.Id);
            }
        }
    }

    public string Protect(string token) => this.protector.Protect(token);

    public Task AdoptAsync(CancellationToken cancellationToken) => store.AdoptAsync(cancellationToken);

    /// <summary>
    /// The chosen connection when the project may use it. Without one, a variable
    /// may be named directly, but only an administrator names one that belongs to a
    /// connection of others: its token would go wherever the address points.
    /// </summary>
    /// <param name="projectId">Null for a project that is just being created.</param>
    /// <param name="host">The host the credential would go to; null when the address does not say.</param>
    public async Task<Connection?> ChooseAsync(
        Guid? projectId, Guid? connectionId, ConnectionKind? kind, string? host, string? variable, bool isAdministrator, List<string> errors, CancellationToken cancellationToken)
    {
        bool MayUse(Connection c) => projectId is { } id ? c.IsFor(id) : c.ForAllProjects;
        if (connectionId is { } chosen && chosen != Guid.Empty)
        {
            var connection = await store.GetAsync(chosen, cancellationToken);
            if (connection is null || !MayUse(connection))
            {
                errors.Add("This connection does not exist or is not shared with the project.");
            }
            else if (connection.Kind != kind)
            {
                errors.Add($"The connection '{connection.Name}' is of the kind {connection.Kind}, which does not fit.");
            }
            else if (host is not null && !string.Equals(connection.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"The address is at {host}, the connection '{connection.Name}' at {connection.Host}.");
            }
            else
            {
                return connection;
            }

            return null;
        }

        if (!string.IsNullOrWhiteSpace(variable))
        {
            var holders = (await store.ListAsync(cancellationToken)).Where(c => c.CredentialEnvVar == variable.Trim()).ToList();
            if (!LocalStageCommands.VariableName.IsMatch(variable.Trim()))
            {
                errors.Add("Give the NAME of an environment variable, never the token itself.");
            }
            else if (!isAdministrator && holders.Count > 0 && !holders.Any(c => MayUse(c) && c.Kind == kind
                && string.Equals(c.Host, host ?? new Connection { Kind = c.Kind }.Host, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"The variable {variable.Trim()} belongs to the connection '{holders[0].Name}'; choose a connection that is shared with the project.");
            }
        }

        return null;
    }

    /// <summary>Asks the service with the credential of the connection. Null: this kind cannot be asked from here.</summary>
    public async Task<(bool? Answers, string Details, Duty? Calls)> LookAsync(Connection connection, CancellationToken cancellationToken)
    {
        if (connection.IsServer)
        {
            return (null, "Its stages tell whether it answers.", null);
        }

        if (connection.Kind == ConnectionKind.Webhook)
        {
            return (null, "It sends its tickets by itself; the last changes of its backlogs tell whether it does.", null);
        }

        if (connection.IsChannel)
        {
            return Credentials.Read(connection.CredentialEnvVar) is null
                ? (false, "Its address cannot be read any more; enter it again.", Duty.Access)
                : (null, "Only a message shows whether it works; send one to try it.", null);
        }

        if (connection.Kind == ConnectionKind.Git)
        {
            return (null, "Its repositories tell whether it answers.", null);
        }

        if (connection.Kind == ConnectionKind.Mcp)
        {
            try
            {
                var tools = await toolServers.OfferedAsync(connection, cancellationToken);
                return (true, $"answers, offers {tools.Count} tools", null);
            }
            catch (InvalidOperationException e)
            {
                return (false, char.ToUpperInvariant(e.Message[0]) + e.Message[1..], e.Message.Contains("token", StringComparison.Ordinal) ? Duty.Access : Duty.Outage);
            }
        }

        var token = Credentials.Read(connection.CredentialEnvVar);
        if (connection.CredentialEnvVar is { } reference && token is null)
        {
            return (false, Credentials.IsStored(reference) ? "The stored token cannot be read any more; enter it again." : $"The variable {reference} is not set on the server.", Duty.Access);
        }

        var server = connection.Address?.TrimEnd('/');
        var ask = connection.Kind switch
        {
            ConnectionKind.GitHub => GithubBacklogSource.ApiBase(new ProjectBacklog { BaseUrl = connection.Address }) + (token is null ? "rate_limit" : "user"),
            ConnectionKind.GitLab => (server ?? "https://gitlab.com") + (token is null ? "/api/v4/projects?per_page=1" : "/api/v4/user"),
            ConnectionKind.Jira => server + (token is null ? "/rest/api/2/serverInfo" : "/rest/api/2/myself"),
            ConnectionKind.Bitbucket => server is null || connection.Host == "bitbucket.org" ? "https://api.bitbucket.org/2.0/user" : server + "/rest/api/latest/projects?limit=1",
            ConnectionKind.Gitea => server + "/api/v1/repos/search?limit=1",
            ConnectionKind.Linear => (server ?? "https://api.linear.app") + "/graphql",
            ConnectionKind.YouTrack => server + "/api/users/me?fields=login",
            ConnectionKind.OpenProject => server + "/api/v3" + (token is null ? string.Empty : "/users/me"),
            ConnectionKind.Redmine => server + (token is null ? "/projects.json?limit=1" : "/users/current.json"),
            ConnectionKind.ServiceNow => server + "/api/now/table/sys_user?sysparm_limit=1&sysparm_fields=sys_id",
            _ => server is null || (connection.Host == "dev.azure.com" && new Uri(server).AbsolutePath == "/") ? null : server + "/_apis/projects?$top=1&api-version=6.0",
        };
        if (ask is null)
        {
            return (null, "Azure DevOps in the cloud is asked per organization; its backlogs tell whether it answers.", null);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, ask);
        request.Headers.Accept.ParseAdd("application/json");
        if (token is not null)
        {
            // Bitbucket has no backlog, and takes the token like most do.
            TrackerToken.Authorize(Enum.TryParse<BacklogSourceType>(connection.Kind.ToString(), out var type) ? type : BacklogSourceType.GitHub, request.Headers, token);
        }

        if (connection.Kind == ConnectionKind.Linear)
        {
            (request.Method, request.Content) = (HttpMethod.Post, JsonContent.Create(new { query = "{ viewer { id } }" }));
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var response = await clients.CreateClient(TrackerToken.HttpClientName).SendAsync(request, patience.Token);
            return (int)response.StatusCode switch
            {
                // It knows the token, which was not given the right to read the account.
                403 when token is not null && connection.Kind == ConnectionKind.Bitbucket => (true, "answers, token accepted", null),
                400 when connection.Kind == ConnectionKind.Linear => (false, "The token is refused; it may have expired.", Duty.Access),
                301 or 307 or 308 => (false, $"It leads to another address: {response.Headers.Location?.GetLeftPart(UriPartial.Authority)}. Enter that one.", Duty.Access),
                // Azure DevOps answers a wrong token with a sign-in page.
                200 when response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true => (true, token is null ? "answers, without a token" : "answers, token accepted", null),
                200 or 203 or 302 or 401 => (false, token is null ? "It wants a token." : "The token is refused; it may have expired.", Duty.Access),
                403 => (false, "The token lacks a right, or the limit of requests is reached.", Duty.Access),
                var status => (false, $"It answers with HTTP {status}.", Duty.Outage),
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return (false, "It does not answer.", Duty.Outage);
        }
    }
}
