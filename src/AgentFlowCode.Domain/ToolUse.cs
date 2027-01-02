namespace AgentFlowCode.Domain;

/// <summary>An agent of a run used a tool (ADR 0067).</summary>
public sealed class ToolUse
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    public string NodeId { get; set; } = string.Empty;

    public string Tool { get; set; } = string.Empty;

    /// <summary>The ticket or page it was about.</summary>
    public string? About { get; set; }

    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Why it did not work.</summary>
    public string? Problem { get; set; }
}
