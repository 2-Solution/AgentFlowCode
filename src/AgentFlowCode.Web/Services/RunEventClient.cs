namespace AgentFlowCode.Web.Services;

using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

/// <summary>Options for the run-event SignalR client.</summary>
public sealed record RunEventClientOptions(string ApiBaseUrl);

/// <summary>
/// SignalR client that receives live run events from the API
/// (<c>/hubs/runs</c>). One per circuit (scoped): the connection ends with
/// the browser page. The server forgets the joined runs of a dropped
/// connection, so they are joined again after a reconnect.
/// </summary>
public class RunEventClient(RunEventClientOptions options, SessionToken? session = null) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly HashSet<string> joined = [];
    private HubConnection? connection;

    /// <summary>A run event arrived.</summary>
    public event Action<RunEventMessage>? RunEventReceived;

    /// <summary>The connection is back; events may have been missed meanwhile.</summary>
    public event Action? Reconnected;

    public virtual async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (this.connection is not null)
        {
            return;
        }

        var created = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(options.ApiBaseUrl), "/hubs/runs"), http => http.AccessTokenProvider = () => session?.GetAsync() ?? Task.FromResult<string?>(null))
            .WithAutomaticReconnect()
            .Build();
        created.On<object>("RunEvent", payload =>
        {
            if (JsonSerializer.Deserialize<RunEventMessage>(payload.ToString() ?? "null", Json) is { } message)
            {
                this.Raise(message);
            }
        });
        created.Reconnected += async _ =>
        {
            foreach (var runId in this.joined.ToList())
            {
                await created.SendAsync("JoinRun", runId);
            }

            this.Reconnected?.Invoke();
        };

        try
        {
            await created.StartAsync(cancellationToken);
            this.connection = created;
        }
        finally
        {
            if (this.connection is null)
            {
                await created.DisposeAsync();
            }
        }
    }

    public virtual async Task JoinRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (this.connection is null)
        {
            throw new InvalidOperationException("Connect before joining a run.");
        }

        this.joined.Add(runId);
        if (this.connection.State == HubConnectionState.Connected)
        {
            await this.connection.InvokeAsync("JoinRun", runId, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (this.connection is not null)
        {
            await this.connection.DisposeAsync();
            this.connection = null;
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Hands an event to the subscribers.</summary>
    protected void Raise(RunEventMessage message) => this.RunEventReceived?.Invoke(message);
}

/// <summary>Run event pushed through SignalR.</summary>
public sealed record RunEventMessage(Guid EventId, Guid RunId, string? NodeId, string Type, string Message, DateTimeOffset Timestamp);
