namespace AgentFlowCode.Domain;

/// <summary>
/// An item of a backlog. Local backlogs keep their items in the database;
/// items of remote sources (Jira/GitHub/GitLab) are mirrored here once their
/// connectors are implemented.
/// </summary>
public sealed class BacklogItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BacklogId { get; set; }

    /// <summary>Item identifier in the source system (Jira key, issue number), if any.</summary>
    public string? ExternalId { get; set; }

    /// <summary>
    /// Type of the item (Story, Bug, Task, Epic, ...). The project wires
    /// workflows per backlog and item type; the task's workflow is resolved
    /// from this type (ADR 0013).
    /// </summary>
    public string ItemTypeName { get; set; } = "Story";

    public List<string> Labels { get; set; } = [];

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>Internal state of the item (ADR 0023); mapped from the
    /// source-specific state by <see cref="BacklogItemStateMapping"/>.</summary>
    public BacklogItemState State { get; set; } = BacklogItemState.Open;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
