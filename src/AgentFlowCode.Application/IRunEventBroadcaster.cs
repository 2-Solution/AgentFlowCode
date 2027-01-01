namespace AgentFlowCode.Application;

using AgentFlowCode.Domain;

/// <summary>
/// Pushes run events to live clients (SignalR in the Api layer).
/// </summary>
public interface IRunEventBroadcaster
{
    Task BroadcastAsync(RunEvent runEvent, CancellationToken cancellationToken = default);
}
