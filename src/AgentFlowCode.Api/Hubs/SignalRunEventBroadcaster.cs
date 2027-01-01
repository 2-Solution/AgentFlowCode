namespace AgentFlowCode.Api.Hubs;

using AgentFlowCode.Application;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

/// <summary>
/// Broadcasts run events to the <see cref="RunsHub"/> group of the run.
/// Payload deliberately excludes prompts/answers content beyond the event
/// message (observability privacy rules, docs/DOCUMENTATION.md).
/// </summary>
public sealed class SignalRunEventBroadcaster(
    IHubContext<RunsHub> hubContext,
    ILogger<SignalRunEventBroadcaster> logger) : IRunEventBroadcaster
{
    public async Task BroadcastAsync(RunEvent runEvent, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            eventId = runEvent.Id,
            runId = runEvent.RunId,
            nodeId = runEvent.NodeId,
            type = runEvent.Type,
            message = runEvent.Message,
            timestamp = runEvent.Timestamp,
        };

        try
        {
            await hubContext.Clients
                .Group(RunsHub.GroupName(runEvent.RunId.ToString()))
                .SendAsync("RunEvent", payload, cancellationToken);
        }
        catch (Exception ex)
        {
            // Broadcasting must never break a run; log and continue.
            logger.LogWarning(ex, "Broadcasting run event {EventId} failed", runEvent.Id);
        }
    }
}
