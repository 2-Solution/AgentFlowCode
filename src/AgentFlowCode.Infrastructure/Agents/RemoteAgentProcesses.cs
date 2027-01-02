namespace AgentFlowCode.Infrastructure.Agents;

using System.Net.Http.Json;

/// <summary>
/// Hands the programs to the container of the agents (ADR 0038). The way is a
/// unix socket in a shared volume, so the two containers need no common
/// network and an agent cannot reach our API.
/// </summary>
public sealed class RemoteAgentProcesses : IAgentProcesses, IDisposable
{
    private static readonly TimeSpan StatusAge = TimeSpan.FromSeconds(10);

    private readonly string socket;
    private readonly HttpClient http;
    private readonly Lock gate = new();
    private readonly Dictionary<string, (DateTime At, string? Reason)> status = [];

    public RemoteAgentProcesses(string socket)
    {
        this.socket = socket;
        this.http = UnixSocketClient.Create(socket);
    }

    public string? WhyUnavailable(string? harness, AgentConnection? connection = null)
    {
        lock (this.gate)
        {
            var key = $"{harness} {connection}";
            if (!this.status.TryGetValue(key, out var known) || DateTime.UtcNow - known.At > StatusAge)
            {
                known = (DateTime.UtcNow, Task.Run(() => this.AskAsync("/status", new AgentQuestion(harness, connection))).GetAwaiter().GetResult());
                this.status[key] = known;
            }

            return known.Reason;
        }
    }

    public async Task<Dictionary<string, List<string>>> SignInsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await this.http.GetFromJsonAsync<Dictionary<string, List<string>>>("/sign-ins", cancellationToken) ?? [];
        }
        catch (HttpRequestException)
        {
            return []; // WhyUnavailable says that the container does not answer.
        }
    }

    public Task<string?> ProbeAsync(AgentConnection connection, CancellationToken cancellationToken) => this.AskAsync("/probe", new AgentQuestion(null, connection));

    public async Task<ProcessResult> RunAsync(AgentRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var id = request.Tools is null ? (Guid?)null : Guid.NewGuid();
            var answering = id is null ? Task.CompletedTask : this.AnswerAsync(id.Value, request.Tools!, ended.Token);
            HttpResponseMessage response;
            try
            {
                response = await this.http.PostAsJsonAsync("/run", request with { ToolsId = id }, cancellationToken);
            }
            finally
            {
                await ended.CancelAsync();
                await answering;
            }

            using var _ = response;
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<ProcessResult>(cancellationToken) ?? throw new InvalidOperationException("The container of the agents gave no result.")
                : throw new InvalidOperationException($"The container of the agents refused: {await response.Content.ReadAsStringAsync(cancellationToken)}");
        }
        catch (HttpRequestException e)
        {
            throw new InvalidOperationException($"The container of the agents does not answer at {this.socket}: {e.Message}", e);
        }
    }

    /// <summary>Fetches what the agent asks its tools; the container cannot come to us.</summary>
    private async Task AnswerAsync(Guid step, ToolAnswer answer, CancellationToken cancellationToken)
    {
        async Task ReplyAsync(ToolRelay.Message message)
        {
            try
            {
                System.Text.Json.Nodes.JsonNode? said = null;
                try
                {
                    said = await answer(message.Body, cancellationToken);
                }
                finally
                {
                    using var _ = await this.http.PostAsJsonAsync($"/tools/{step}/{message.Id}", new ToolReply(said), cancellationToken);
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
            {
                // The step has ended, or the next question will tell.
            }
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var response = await this.http.GetAsync($"/tools/{step}", cancellationToken);
                if (response.StatusCode == System.Net.HttpStatusCode.OK && await response.Content.ReadFromJsonAsync<ToolRelay.Message>(cancellationToken) is { } message)
                {
                    _ = ReplyAsync(message);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (HttpRequestException)
            {
                try
                {
                    await Task.Delay(500, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    public void Dispose() => this.http.Dispose();

    private async Task<string?> AskAsync(string path, AgentQuestion question)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        try
        {
            using var answer = await this.http.PostAsJsonAsync(path, question, timeout.Token);
            var reason = await answer.EnsureSuccessStatusCode().Content.ReadAsStringAsync(timeout.Token);
            return reason.Length == 0 ? null : reason;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return $"the container of the agents does not answer at {this.socket}.";
        }
    }
}

/// <param name="Body">Null when nothing is to be said.</param>
public sealed record ToolReply(System.Text.Json.Nodes.JsonNode? Body);
