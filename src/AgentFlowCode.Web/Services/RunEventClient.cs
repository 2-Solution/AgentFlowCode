namespace AgentFlowCode.Web.Services;

using Microsoft.AspNetCore.SignalR.Client;

/// <summary>Options for the run-event SignalR client.</summary>
public sealed record RunEventClientOptions(string ApiBaseUrl);

/// <summary>
/// SignalR client that receives live run events from the API
/// (<c>/hubs/runs</c>).
/// </summary>
public class RunEventClient
{
    private readonly RunEventClientOptions options;
    private HubConnection? connection;

    public RunEventClient(RunEventClientOptions options)
    {
        this.options = options;
    }

    public event Action<RunEventMessage>? RunEventReceived;

    public virtual async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (this.connection is { State: HubConnectionState.Connected or HubConnectionState.Connecting })
        {
            return;
        }

        this.connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(this.options.ApiBaseUrl), "/hubs/runs"))
            .WithAutomaticReconnect()
            .Build();

        this.connection.On<object>("RunEvent", payload =>
        {
            var message = System.Text.Json.JsonSerializer.Deserialize<RunEventMessage>(
                payload.ToString() ?? string.Empty,
                new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
            if (message is not null)
            {
                this.RunEventReceived?.Invoke(message);
            }
        });

        await this.connection.StartAsync(cancellationToken);
    }

    public virtual async Task JoinRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (this.connection is not null)
        {
            await this.connection.SendAsync("JoinRun", runId, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (this.connection is not null)
        {
            await this.connection.DisposeAsync();
            this.connection = null;
        }
    }
}

/// <summary>Run event pushed through SignalR.</summary>
public sealed record RunEventMessage(Guid EventId, Guid RunId, string? NodeId, string Type, string Message, DateTimeOffset Timestamp);
