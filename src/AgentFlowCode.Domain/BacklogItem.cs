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

    /// <summary>Place in the order of the backlog; null until somebody ordered it (ADR 0046).</summary>
    public int? Rank { get; set; }

    /// <summary>Wave or sprint, counted from 1.</summary>
    public int? Wave { get; set; }

    /// <summary>Items of the same backlog that come first.</summary>
    public List<Guid> DependsOn { get; set; } = [];

    /// <summary>The larger item of the same backlog it is a part of.</summary>
    public Guid? ParentId { get; set; }

    /// <summary>Keys of the tickets its tracker links it with; they may be ones this backlog does not hold.</summary>
    public List<string> LinkKeys { get; set; } = [];

    /// <summary>Only on the way from a tracker: the key <see cref="ParentId"/> is found with. Not stored.</summary>
    public string? ParentKey { get; set; }

    public BacklogWorker WorkedBy { get; set; } = BacklogWorker.Agents;

    /// <summary>The person who does it, as free text.</summary>
    public string? AssignedTo { get; set; }

    /// <summary>A workflow for this item alone; it comes before every other wiring.</summary>
    public Guid? WorkflowId { get; set; }

    /// <summary>The repository the work is done in; null takes the usual one of the backlog.</summary>
    public Guid? RepositoryId { get; set; }

    /// <summary>Its state in the process of the backlog (ADR 0068); null without one.</summary>
    public string? Phase { get; set; }

    public DateTimeOffset? PhaseSince { get; set; }

    /// <summary>What <see cref="State"/> was when the process last looked; another one means that somebody moved it in the tracker.</summary>
    public BacklogItemState? PhaseSeen { get; set; }

    /// <summary>Why it does not go on.</summary>
    public string? PhaseNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
