namespace AgentFlowCode.Domain;

/// <summary>
/// A single event observed during a run (state change, question, completion).
/// </summary>
public sealed class RunEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    /// <summary>Node the event belongs to, if any.</summary>
    public string? NodeId { get; set; }

    /// <summary>Event type, one of <see cref="RunEventTypes"/>.</summary>
    public string Type { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optional structured payload as JSON.</summary>
    public string? PayloadJson { get; set; }
}
