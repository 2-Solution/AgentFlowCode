namespace AgentFlowCode.Infrastructure.Agents;

using System.Net.Http.Json;
using System.Net.Sockets;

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
        this.http = new HttpClient(new SocketsHttpHandler
        {
            ConnectCallback = async (_, cancellationToken) =>
            {
                var connection = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await connection.ConnectAsync(new UnixDomainSocketEndPoint(socket), cancellationToken);
                    return new NetworkStream(connection, ownsSocket: true);
                }
                catch
                {
                    connection.Dispose();
                    throw;
                }
            },
        })
        {
            BaseAddress = new Uri("http://agents"),
            Timeout = Timeout.InfiniteTimeSpan, // The caller limits the time of a step.
        };
    }

    public string? WhyUnavailable(string? harness)
    {
        lock (this.gate)
        {
            var key = harness ?? string.Empty;
            if (!this.status.TryGetValue(key, out var known) || DateTime.UtcNow - known.At > StatusAge)
            {
                known = (DateTime.UtcNow, Task.Run(() => this.AskAsync(key)).GetAwaiter().GetResult());
                this.status[key] = known;
            }

            return known.Reason;
        }
    }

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

    private async Task<string?> AskAsync(string harness)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            var reason = await this.http.GetStringAsync($"/status?harness={Uri.EscapeDataString(harness)}", timeout.Token);
            return reason.Length == 0 ? null : reason;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return $"the container of the agents does not answer at {this.socket}.";
        }
    }
}
