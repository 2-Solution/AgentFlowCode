namespace AgentFlowCode.Infrastructure.Agents;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

/// <summary>
/// Tool servers (MCP) of the connections (ADR 0067). The control speaks with them, so
/// their token never reaches an agent, and only accepted tools are offered: a server
/// that gets a new tool over night gives it to nobody.
/// </summary>
public sealed partial class ToolServers(IConnectionStore connections, IHttpClientFactory clients) : IToolServers
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CallPatience = TimeSpan.FromMinutes(2);

    public async Task<IStepTools> OpenAsync(Guid? projectId, string server, bool mayChange, CancellationToken cancellationToken)
    {
        var connection = (await connections.ListAsync(cancellationToken)).FirstOrDefault(c =>
            c.Kind == ConnectionKind.Mcp && string.Equals(c.Name, server, StringComparison.OrdinalIgnoreCase)
            && (projectId is { } id ? c.IsFor(id) : c.ForAllProjects))
            ?? throw new InvalidOperationException($"there is no tool server '{server}' for this project.");
        var accepted = connection.ReadTools.Concat(mayChange ? connection.ChangeTools : []).ToHashSet(StringComparer.Ordinal);
        if (accepted.Count == 0)
        {
            throw new InvalidOperationException($"no tool of the server '{connection.Name}' is accepted for this; an administrator chooses them under Resources.");
        }

        var client = await this.ConnectAsync(connection, cancellationToken);
        try
        {
            var tools = (await ListAsync(client, connection, cancellationToken)).Where(t => accepted.Contains(t.Name)).ToList();
            return new ServerTools(client, connection, tools);
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    public async Task<IReadOnlyList<StepTool>> OfferedAsync(Connection connection, CancellationToken cancellationToken)
    {
        await using var client = await this.ConnectAsync(connection, cancellationToken);
        return [.. (await ListAsync(client, connection, cancellationToken)).Select(t => Describe(t, t.Name))];
    }

    private async Task<McpClient> ConnectAsync(Connection connection, CancellationToken cancellationToken)
    {
        var token = Credentials.Read(connection.CredentialEnvVar);
        if (connection.CredentialEnvVar is not null && token is null)
        {
            throw new InvalidOperationException($"the token of the server '{connection.Name}' is missing.");
        }

        var options = new HttpClientTransportOptions { Endpoint = new Uri(connection.Address!), Name = connection.Name };
        if (token is not null)
        {
            options.AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" };
        }

        return await AskAsync(
            connection, Patience, async limit => await McpClient.CreateAsync(new HttpClientTransport(options, clients.CreateClient(TrackerToken.HttpClientName), ownsHttpClient: true), cancellationToken: limit), cancellationToken);
    }

    private static async Task<IList<McpClientTool>> ListAsync(McpClient client, Connection connection, CancellationToken cancellationToken) =>
        await AskAsync(connection, Patience, async limit => await client.ListToolsAsync(cancellationToken: limit), cancellationToken);

    private static async Task<T> AskAsync<T>(Connection connection, TimeSpan patience, Func<CancellationToken, Task<T>> ask, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(patience);
        try
        {
            return await ask(limit.Token);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested && e is HttpRequestException or McpException or OperationCanceledException or IOException or System.Text.Json.JsonException)
        {
            // Its own words could hold what was sent to it.
            throw new InvalidOperationException(
                e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden } ? $"the server '{connection.Name}' refuses the token."
                : e is OperationCanceledException ? $"the server '{connection.Name}' did not answer in time." : $"the server '{connection.Name}' does not answer as a tool server.", e);
        }
    }

    private static StepTool Describe(McpClientTool tool, string name) =>
        new(name, tool.Description, JsonNode.Parse(tool.JsonSchema.GetRawText()) as JsonObject ?? [], tool.ProtocolTool.Annotations?.ReadOnlyHint != true);

    /// <summary>Two servers may both have a tool 'search'; models take 64 letters at most.</summary>
    internal static string NameOf(string server, string tool)
    {
        var name = $"{NotAllowed().Replace(server.ToLowerInvariant(), "_").Trim('_')}_{NotAllowed().Replace(tool, "_")}";
        return name.Length <= 64 ? name : name[..55] + "_" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..8];
    }

    [GeneratedRegex("[^A-Za-z0-9_-]+")]
    private static partial Regex NotAllowed();

    private sealed class ServerTools(McpClient client, Connection connection, IReadOnlyList<McpClientTool> tools) : IStepTools, IAsyncDisposable
    {
        private readonly Dictionary<string, McpClientTool> byName = tools.DistinctBy(t => NameOf(connection.Name, t.Name)).ToDictionary(t => NameOf(connection.Name, t.Name));

        public Task<IReadOnlyList<StepTool>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StepTool>>([.. this.byName.Select(t => Describe(t.Value, t.Key) with { Changes = connection.ChangeTools.Contains(t.Value.Name) })]);

        public async Task<StepToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken)
        {
            var values = arguments.ToDictionary(a => a.Key, a => (object?)a.Value);
            var result = await AskAsync(
                connection, CallPatience, async limit => await client.CallToolAsync(this.byName[name].Name, values, cancellationToken: limit), cancellationToken);
            var text = string.Join("\n\n", result.Content.Select(c => c switch
            {
                TextContentBlock t => t.Text,
                EmbeddedResourceBlock { Resource: TextResourceContents r } => r.Text,
                ResourceLinkBlock l => $"{l.Name}: {l.Uri}",
                _ => $"[{c.Type}, not shown]",
            }));
            return new StepToolResult(result.IsError != true, text.Length > 0 ? text : result.StructuredContent?.ToString() ?? "Done.");
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();
    }
}
