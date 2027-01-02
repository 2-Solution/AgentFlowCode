namespace AgentFlowCode.Infrastructure.Agents;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using AgentFlowCode.Application.Execution;

/// <summary>Answers one message of the Model Context Protocol; null when none is expected.</summary>
public delegate Task<JsonNode?> ToolAnswer(JsonNode message, CancellationToken cancellationToken);

/// <summary>The side of a tool server in the Model Context Protocol, as far as an agent needs it.</summary>
public static class ToolDialog
{
    public const string ServerName = "agentflow";
    private const string Version = "2025-06-18";

    public static ToolAnswer For(IStepTools tools) => (message, cancellationToken) => AnswerAsync(tools, message, cancellationToken);

    private static async Task<JsonNode?> AnswerAsync(IStepTools tools, JsonNode message, CancellationToken cancellationToken)
    {
        if (message is not JsonObject asked || asked["id"] is not { } id)
        {
            return null; // Something to know, such as "initialized".
        }

        JsonNode? result = (asked["method"] as JsonValue)?.ToString() switch
        {
            "initialize" => new JsonObject
            {
                ["protocolVersion"] = (asked["params"]?["protocolVersion"] as JsonValue)?.ToString() ?? Version,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                ["serverInfo"] = new JsonObject { ["name"] = ServerName, ["version"] = "1" },
            },
            "ping" => new JsonObject(),
            "tools/list" => new JsonObject { ["tools"] = new JsonArray([.. (await tools.ListAsync(cancellationToken)).Select(Describe)]) },
            "tools/call" => await CallAsync(tools, asked["params"], cancellationToken),
            _ => null,
        };
        return result is null
            ? new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" } }
            : new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };
    }

    private static JsonObject Describe(StepTool tool) => new()
    {
        ["name"] = tool.Name, ["description"] = tool.Description, ["inputSchema"] = tool.Schema.DeepClone(),
        ["annotations"] = new JsonObject { ["readOnlyHint"] = !tool.Changes },
    };

    private static async Task<JsonObject> CallAsync(IStepTools tools, JsonNode? call, CancellationToken cancellationToken)
    {
        var (succeeded, text) = await tools.CallAsync((call?["name"] as JsonValue)?.ToString() ?? string.Empty, call?["arguments"]?.DeepClone() as JsonObject ?? [], cancellationToken);
        return new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = !succeeded };
    }
}

/// <summary>
/// The tools of one step at an address of this machine only, while the step runs (ADR
/// 0067). The key differs per step and goes to its program alone, so a step of another
/// run that finds the port gets nothing.
/// </summary>
internal sealed class ToolGateway : IAsyncDisposable
{
    public const string KeyVariable = "AGENTFLOW_TOOLS_KEY";
    private const int MaxMessage = 1_000_000;

    private readonly HttpListener listener;
    private readonly ToolAnswer answer;
    private readonly CancellationTokenSource stop = new();
    private readonly Task serving;

    private ToolGateway(HttpListener listener, string url, ToolAnswer answer)
    {
        (this.listener, this.Url, this.answer) = (listener, url, answer);
        this.serving = this.ServeAsync();
    }

    public string Url { get; }

    public string Key { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static ToolGateway Start(ToolAnswer answer)
    {
        // Without rights of an administrator, Windows lets a program listen at this name only.
        var host = OperatingSystem.IsWindows() ? "localhost" : "127.0.0.1";
        for (var attempt = 1; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://{host}:{port}/");
            try
            {
                listener.Start();
                return new ToolGateway(listener, $"http://{host}:{port}/mcp", answer);
            }
            catch (HttpListenerException) when (attempt < 10)
            {
                listener.Close(); // Somebody else was faster with this port.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await this.stop.CancelAsync();
        this.listener.Close();
        await this.serving;
        this.stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!this.stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await this.listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => this.HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            var (status, body) = await this.AnswerAsync(context.Request);
            context.Response.StatusCode = (int)status;
            if (body is not null)
            {
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body.ToJsonString()), this.stop.Token);
            }

            context.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or OperationCanceledException or InvalidOperationException or IOException)
        {
            try
            {
                context.Response.Abort(); // The step has ended, or its program went away.
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> AnswerAsync(HttpListenerRequest request)
    {
        // A page in a browser could send a request here, but not with this header.
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Headers["Authorization"] ?? string.Empty), Encoding.UTF8.GetBytes("Bearer " + this.Key)))
        {
            return (HttpStatusCode.Forbidden, null);
        }

        if (request.HttpMethod != "POST")
        {
            return (request.HttpMethod == "DELETE" ? HttpStatusCode.NoContent : HttpStatusCode.MethodNotAllowed, null);
        }

        if (request.ContentLength64 > MaxMessage)
        {
            return (HttpStatusCode.RequestEntityTooLarge, null);
        }

        JsonNode? message;
        try
        {
            message = await JsonNode.ParseAsync(request.InputStream, cancellationToken: this.stop.Token);
        }
        catch (JsonException)
        {
            return (HttpStatusCode.BadRequest, null);
        }

        if (message is null)
        {
            return (HttpStatusCode.BadRequest, null);
        }

        try
        {
            return await this.answer(message, this.stop.Token) is { } said ? (HttpStatusCode.OK, said) : (HttpStatusCode.Accepted, null);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
        {
            return (HttpStatusCode.BadGateway, null); // The control is not there; the agent goes on without.
        }
    }
}

/// <summary>
/// Brings messages of an agent in the container to the control, which asks for them:
/// nothing in the container can open a connection to it (ADR 0038).
/// </summary>
public sealed class ToolRelay
{
    private readonly ConcurrentDictionary<Guid, Step> steps = new();

    public sealed record Message(Guid Id, JsonNode Body);

    /// <summary>Takes the messages of a step until the returned thing is disposed.</summary>
    public IDisposable Open(Guid step, out ToolAnswer answer)
    {
        var opened = this.steps[step] = new Step();
        answer = async (message, cancellationToken) =>
        {
            var waiting = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var id = Guid.NewGuid();
            opened.Waiting[id] = waiting;
            try
            {
                await opened.Messages.Writer.WriteAsync(new Message(id, message), cancellationToken);
                return await waiting.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                opened.Waiting.TryRemove(id, out _);
            }
        };
        return new Closing(() =>
        {
            if (this.steps.TryRemove(step, out var closed))
            {
                closed.Messages.Writer.TryComplete();
            }
        });
    }

    /// <summary>The next message of a step; null when there was none for a while, or the step has ended.</summary>
    public async Task<Message?> NextAsync(Guid step, TimeSpan patience, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(patience);
        try
        {
            while (!this.steps.ContainsKey(step))
            {
                await Task.Delay(50, timeout.Token); // The control may ask before the step has begun.
            }

            return this.steps.TryGetValue(step, out var opened) ? await opened.Messages.Reader.ReadAsync(timeout.Token) : null;
        }
        catch (Exception e) when (e is ChannelClosedException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public void Answer(Guid step, Guid message, JsonNode? answer)
    {
        if (this.steps.TryGetValue(step, out var opened) && opened.Waiting.TryRemove(message, out var waiting))
        {
            waiting.TrySetResult(answer);
        }
    }

    private sealed class Step
    {
        public Channel<Message> Messages { get; } = Channel.CreateBounded<Message>(100);

        public ConcurrentDictionary<Guid, TaskCompletionSource<JsonNode?>> Waiting { get; } = new();
    }

    private sealed class Closing(Action close) : IDisposable
    {
        public void Dispose() => close();
    }
}
