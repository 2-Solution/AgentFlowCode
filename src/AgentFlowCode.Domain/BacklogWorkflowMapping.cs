namespace AgentFlowCode.Domain;

/// <summary>
/// Wires one backlog item type of a backlog to a workflow from the catalog:
/// the project decides which workflow runs for which kind of work (ADR 0013).
/// </summary>
public sealed class BacklogWorkflowMapping
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BacklogId { get; set; }

    /// <summary>Backlog item type this mapping applies to (Story, Bug, Task, Epic, ...).</summary>
    public string ItemTypeName { get; set; } = string.Empty;

    /// <summary>Catalog workflow that runs for items of this type.</summary>
    public Guid WorkflowId { get; set; }
}
