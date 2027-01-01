namespace AgentFlowCode.Api;

using System.Net.Http.Headers;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Stages;
using Microsoft.AspNetCore.DataProtection;

/// <summary>What the controllers need around connections (ADR 0055): choosing one, its token, and whether it answers.</summary>
public sealed class Connections(
    IConnectionStore store, IDataProtectionProvider protection, IHttpClientFactory clients, ILogger<Connections> logger)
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
            _ => server is null || (connection.Host == "dev.azure.com" && new Uri(server).AbsolutePath == "/") ? null : server + "/_apis/projects?$top=1&api-version=6.0",
        };
        if (ask is null)
        {
            return (null, "Azure DevOps in the cloud is asked per organization; its backlogs tell whether it answers.", null);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, ask);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Authorization = token is null ? null : connection.Kind switch
        {
            ConnectionKind.Jira => JiraBacklogSource.Authorization(token),
            ConnectionKind.AzureDevOps => new AuthenticationHeaderValue("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":" + token))),
            _ => new AuthenticationHeaderValue("Bearer", token),
        };
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var response = await clients.CreateClient(TrackerToken.HttpClientName).SendAsync(request, patience.Token);
            return (int)response.StatusCode switch
            {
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
