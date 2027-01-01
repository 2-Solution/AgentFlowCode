namespace AgentFlowCode.Domain;

/// <summary>
/// Execution state of one node within a run.
/// </summary>
public sealed class NodeRun
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    /// <summary>Node identifier from the workflow definition.</summary>
    public string NodeId { get; set; } = string.Empty;

    /// <summary>Human readable title from the workflow definition.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Agent role (architect / implementer / code-reviewer / ...).</summary>
    public string Role { get; set; } = string.Empty;

    public NodeRunState State { get; set; } = NodeRunState.Pending;

    /// <summary>How often this node has been (re-)executed in review loops.</summary>
    public int Iteration { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Deterministic stub output of the node.</summary>
    public string? Output { get; set; }

    public string? ErrorMessage { get; set; }
}
