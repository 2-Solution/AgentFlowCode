namespace AgentFlowCode.Api.Assistant;

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Api.Contracts;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

public sealed record ToolResult(bool Succeeded, string Text);

/// <summary>
/// Runs a tool as a request to our own API with the token of the person. So
/// every check, every right and every entry in a history is the one of the app.
/// </summary>
public sealed partial class ToolRunner(IHttpClientFactory clients, IServer server, IConfiguration configuration)
{
    public const string HttpClientName = "Self";

    /// <summary>Only with this does an access key reach more than /mcp; it never leaves the process.</summary>
    public const string PassHeader = "X-Tool-Pass";

    private const int Longest = 60_000;

    /// <summary>Big, and of no use to a reader that cannot draw.</summary>
    private static readonly string[] Left = ["mermaid", "layout", "events", "tokenEnvVar", "apiKeyEnvVar"];

    public static string Pass { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>What is wrong with the arguments, or null.</summary>
    public static string? WhyRefused(AppTool tool, JsonObject arguments)
    {
        if (arguments.FirstOrDefault(a => tool.Arguments.All(t => t.Name != a.Key)) is { Key: { } unknown })
        {
            return $"{tool.Name} has no argument '{unknown}'.";
        }

        foreach (var argument in tool.Arguments)
        {
            var value = arguments[argument.Name];
            if (value is null)
            {
                if (!argument.IsOptional)
                {
                    return $"{tool.Name} needs '{argument.Name}'.";
                }

                continue;
            }

            var fits = value.GetValueKind() switch
            {
                JsonValueKind.String => argument.Type == "string" || (argument.Type == "id" && Guid.TryParse(value.GetValue<string>(), out _)),
                JsonValueKind.Number => argument.Type == "integer" && value.AsValue().TryGetValue<int>(out _),
                JsonValueKind.True or JsonValueKind.False => argument.Type == "boolean",
                JsonValueKind.Object => argument.Type == "object" && value.AsObject().All(v => v.Value?.GetValueKind() == JsonValueKind.String),
                JsonValueKind.Array => argument.Type is "ids" or "strings" && value.AsArray().All(v => v?.GetValueKind() == JsonValueKind.String && (argument.Type == "strings" || Guid.TryParse(v.GetValue<string>(), out _))),
                _ => false,
            };
            if (!fits)
            {
                return $"'{argument.Name}' must be {(argument.Type == "id" ? "an id from one of the lists" : argument.Type == "ids" ? "a list of ids" : argument.Type == "strings" ? "a list of texts" : $"of type {argument.Type}")}.";
            }

            if (argument.OneOf is { } values && !values.Contains(value.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                return $"'{argument.Name}' is one of: {string.Join(", ", values)}.";
            }
        }

        return null;
    }

    /// <param name="secret">What a person entered for it. It goes to the API and nowhere else.</param>
    public async Task<ToolResult> RunAsync(AppTool tool, JsonObject arguments, string token, CancellationToken cancellationToken, string? secret = null)
    {
        if (WhyRefused(tool, arguments) is { } reason)
        {
            return new ToolResult(false, reason);
        }

        if (tool.Name == AppTools.StartWork)
        {
            return await this.StartWorkAsync(arguments, token, cancellationToken);
        }

        var (before, problem) = await this.BeforeAsync(tool, arguments, token, cancellationToken);
        if (problem is not null)
        {
            return new ToolResult(false, problem);
        }

        var named = new JsonObject(arguments.Where(a => a.Value is not null && !tool.Route.Contains($"{{{a.Key}}}", StringComparison.Ordinal)).Select(a => KeyValuePair.Create(a.Key, a.Value?.DeepClone())));
        var body = tool.Before?.Body is { } make ? make(before!, named) : Over(tool.Defaults, before, named);
        if (secret is not null && tool.Secret is { } wanted)
        {
            body[wanted.Field] = secret;
        }

        var result = await this.SendAsync(tool.Method, tool.Route, arguments, token, cancellationToken, body);
        return secret is null ? result : result with { Text = result.Text.Replace(secret, "***", StringComparison.Ordinal) };
    }

    /// <summary>How the thing is that a tool changes; both are null when the tool does not ask.</summary>
    public async Task<(JsonObject? Before, string? Problem)> BeforeAsync(AppTool tool, JsonObject arguments, string token, CancellationToken cancellationToken)
    {
        if (tool.Before is not { } known)
        {
            return (null, null);
        }

        var (root, problem) = await this.LookAsync(known.Route, arguments, token, cancellationToken);
        return root is null ? (null, problem) : known.Find(root, arguments) is { } before ? (before, null) : (null, "This does not exist.");
    }

    /// <summary>Reads for the system itself: nothing is left out or cut off. Never for an AI.</summary>
    public async Task<(JsonNode? Found, string? Problem)> LookAsync(string route, JsonObject arguments, string token, CancellationToken cancellationToken)
    {
        var result = await this.SendAsync("GET", route, arguments, token, cancellationToken, isWhole: true);
        return result.Succeeded ? (JsonNode.Parse(result.Text), null) : (null, result.Text);
    }

    private static JsonObject Over(params JsonObject?[] layers)
    {
        var all = new JsonObject();
        foreach (var (name, value) in layers.SelectMany(l => l ?? []))
        {
            all[name] = value?.DeepClone();
        }

        return all;
    }

    /// <summary>Reads one address of the API, for example to see whether something exists.</summary>
    public Task<ToolResult> ReadAsync(string path, string token, CancellationToken cancellationToken) =>
        this.SendAsync("GET", path, [], token, cancellationToken);

    private async Task<ToolResult> StartWorkAsync(JsonObject arguments, string token, CancellationToken cancellationToken)
    {
        var projectId = arguments["projectId"]!.GetValue<string>();
        var project = await this.ReadAsync($"api/projects/{Guid.Parse(projectId)}", token, cancellationToken);
        if (!project.Succeeded)
        {
            return project;
        }

        var backlog = JsonNode.Parse(project.Text)?["backlogs"]?.AsArray().FirstOrDefault(b => b?["sourceType"]?.GetValue<string>() == "Local")?["id"]?.GetValue<string>();
        if (backlog is null)
        {
            return new ToolResult(false, "The tickets of this project live elsewhere. Start one of them instead.");
        }

        var ticket = new JsonObject { ["projectId"] = projectId, ["backlogId"] = backlog, ["title"] = arguments["title"]!.DeepClone(), ["description"] = arguments["description"]!.DeepClone() };
        const string Items = "api/projects/{projectId}/backlogs/{backlogId}/items";
        var created = await this.SendAsync("POST", Items, ticket, token, cancellationToken);
        if (!created.Succeeded)
        {
            return created;
        }

        var item = JsonNode.Parse(created.Text)!["id"]!.GetValue<string>();
        var started = await this.SendAsync("POST", "api/tasks", new JsonObject
        {
            ["projectId"] = projectId, ["backlogItemId"] = item, ["title"] = ticket["title"]!.DeepClone(), ["description"] = ticket["description"]!.DeepClone(),
        }, token, cancellationToken);
        if (!started.Succeeded)
        {
            // Without a workflow the wish must not stay behind as a ticket. One with a task keeps it: the API refuses.
            var tasks = await this.ReadAsync("api/tasks", token, cancellationToken);
            if (tasks.Succeeded && !tasks.Text.Contains(item, StringComparison.OrdinalIgnoreCase))
            {
                await this.SendAsync("DELETE", Items + "/{itemId}", new JsonObject { ["projectId"] = projectId, ["backlogId"] = backlog, ["itemId"] = item }, token, cancellationToken);
            }
        }

        return started;
    }

    private async Task<ToolResult> SendAsync(string method, string route, JsonObject arguments, string token, CancellationToken cancellationToken, JsonNode? made = null, bool isWhole = false)
    {
        var body = new JsonObject();
        foreach (var (name, value) in arguments)
        {
            if (route.Contains($"{{{name}}}", StringComparison.Ordinal))
            {
                route = route.Replace($"{{{name}}}", Uri.EscapeDataString(value!.ToString()), StringComparison.Ordinal);
            }
            else
            {
                body[name] = value?.DeepClone();
            }
        }

        route = Unnamed().Replace(route, string.Empty); // A filter nobody gave.
        using var client = clients.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(this.OwnAddress(), route));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add(PassHeader, Pass);
        if (method is "POST" or "PUT")
        {
            request.Content = new StringContent((made ?? body).ToJsonString(), Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return new ToolResult(true, isWhole ? text : Shorten(text));
        }

        return new ToolResult(false, Errors(text) ?? (int)response.StatusCode switch
        {
            401 => "You are not signed in any more.",
            403 => "You may not do this.",
            404 => "This does not exist.",
            var code => $"The server refused it ({code}).",
        });
    }

    private static string? Errors(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<ValidationProblemDto>(text, JsonSerializerOptions.Web)?.Errors is { Count: > 0 } errors ? string.Join(" ", errors) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Shorten(string text)
    {
        if (text.Length == 0)
        {
            return "Done.";
        }

        var node = JsonNode.Parse(text);
        Drop(node);
        var json = node?.ToJsonString(Plain) ?? "null";
        return json.Length <= Longest ? json : json[..Longest] + "\n... cut off here: there is more than fits.";

        static void Drop(JsonNode? node)
        {
            if (node is JsonObject thing)
            {
                foreach (var name in Left)
                {
                    thing.Remove(name);
                }

                foreach (var (_, value) in thing)
                {
                    Drop(value);
                }
            }
            else if (node is JsonArray list)
            {
                foreach (var value in list)
                {
                    Drop(value);
                }
            }
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"[?&]\w+=\{\w+\}$")]
    private static partial System.Text.RegularExpressions.Regex Unnamed();

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private Uri OwnAddress()
    {
        var address = configuration["Assistant:ApiAddress"]
            ?? server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? "http://localhost";
        var port = new Uri(address.Replace("//+", "//localhost", StringComparison.Ordinal).Replace("//*", "//localhost", StringComparison.Ordinal));
        return port.Host is "localhost" or "127.0.0.1" || configuration["Assistant:ApiAddress"] is not null ? port : new UriBuilder("http", "127.0.0.1", port.Port).Uri;
    }
}
