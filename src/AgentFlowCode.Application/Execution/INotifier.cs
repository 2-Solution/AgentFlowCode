namespace AgentFlowCode.Application.Execution;

/// <summary>Tells people something over a channel: a connection (ADR 0074), or one the server is set up with (ADR 0047).</summary>
public interface INotifier
{
    /// <summary>Names of the channels; a workflow names one, never an address.</summary>
    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Returns why it was not delivered, or null.</summary>
    /// <param name="projectId">The project of the run; a channel that is not for it stays closed.</param>
    Task<string?> SendAsync(Guid? projectId, string channel, string title, string text, Guid taskId, CancellationToken cancellationToken);

    /// <summary>A message that says only that the channel works. Returns why it was not delivered, or null.</summary>
    Task<string?> TryAsync(AgentFlowCode.Domain.Connection channel, CancellationToken cancellationToken);
}
