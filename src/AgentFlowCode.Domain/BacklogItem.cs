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

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
