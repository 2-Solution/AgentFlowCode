namespace AgentFlowCode.Domain;

/// <summary>
/// A single execution of a task's workflow.
/// </summary>
public sealed class WorkflowRun
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TaskId { get; set; }

    /// <summary>The workflow as it was when the run began; empty for runs from before ADR 0039.</summary>
    public string WorkflowYaml { get; set; } = string.Empty;

    /// <summary>Revision of the workflow it ran with (ADR 0041); 0 when unknown.</summary>
    public int WorkflowRevision { get; set; }

    public RunState State { get; set; } = RunState.Pending;

    /// <summary>Node the run is currently waiting on or executing, if any.</summary>
    public string? CurrentNodeId { get; set; }

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Final output of the workflow, if completed.</summary>
    public string? FinalOutput { get; set; }

    public string? ErrorMessage { get; set; }

    public List<NodeRun> NodeRuns { get; set; } = [];

    public List<AgentQuestion> Questions { get; set; } = [];

    public List<RunEvent> Events { get; set; } = [];
}
