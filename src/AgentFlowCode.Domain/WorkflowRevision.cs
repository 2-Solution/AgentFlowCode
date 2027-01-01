namespace AgentFlowCode.Domain;

/// <summary>One saved state of a workflow: who changed it, when, and what it was then (ADR 0041).</summary>
public sealed class WorkflowRevision
{
    public Guid WorkflowId { get; set; }

    /// <summary>Counts from 1 within the workflow.</summary>
    public int Number { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string Yaml { get; set; } = string.Empty;

    /// <summary>Name of the person, or null for the system and for states older than the history.</summary>
    public string? ChangedBy { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>The revision this one brought back, if it did.</summary>
    public int? RestoredFrom { get; set; }
}
