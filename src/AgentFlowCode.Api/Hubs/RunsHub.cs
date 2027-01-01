namespace AgentFlowCode.Api.Hubs;

using Microsoft.AspNetCore.SignalR;

/// <summary>
/// Live run events hub. Clients join a per-run group via
/// <c>JoinRun(runId)</c> and receive <c>RunEvent</c> messages.
/// </summary>
public sealed class RunsHub : Hub
{
    public Task JoinRun(string runId) =>
        this.Groups.AddToGroupAsync(this.Context.ConnectionId, GroupName(runId));

    public Task LeaveRun(string runId) =>
        this.Groups.RemoveFromGroupAsync(this.Context.ConnectionId, GroupName(runId));

    public static string GroupName(string runId) => $"run:{runId}";
}
