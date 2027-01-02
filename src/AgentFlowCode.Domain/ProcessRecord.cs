namespace AgentFlowCode.Domain;

/// <summary>A process as it is stored (ADR 0068).</summary>
public sealed class ProcessRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The project it belongs to; null is for all.</summary>
    public Guid? ProjectId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Yaml { get; set; } = string.Empty;

    /// <summary>Counted up with every change, so that two people do not overwrite each other.</summary>
    public int Revision { get; set; } = 1;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string? UpdatedBy { get; set; }
}
