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
            using var response = await this.http.PostAsJsonAsync("/run", request, cancellationToken);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<ProcessResult>(cancellationToken) ?? throw new InvalidOperationException("The container of the agents gave no result.")
                : throw new InvalidOperationException($"The container of the agents refused: {await response.Content.ReadAsStringAsync(cancellationToken)}");
        }
        catch (HttpRequestException e)
        {
            throw new InvalidOperationException($"The container of the agents does not answer at {this.socket}: {e.Message}", e);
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
