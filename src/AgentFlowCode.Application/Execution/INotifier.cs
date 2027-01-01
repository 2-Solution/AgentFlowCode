namespace AgentFlowCode.Application.Execution;

/// <summary>Tells people something over the channels the server is set up with (ADR 0047).</summary>
public interface INotifier
{
    /// <summary>Names of the channels; a workflow names one, never an address.</summary>
    IReadOnlyList<string> Channels { get; }

    /// <summary>Returns why it was not delivered, or null.</summary>
    Task<string?> SendAsync(string channel, string title, string text, Guid taskId, CancellationToken cancellationToken);
}
