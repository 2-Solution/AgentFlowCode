namespace AgentFlowCode.Domain;

/// <summary>Work that comes again and again (ADR 0068); each time it is due, each repository gets an ordinary ticket.</summary>
public sealed class RecurringWork
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProjectId { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>What is to be done; the text of each ticket.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Where the tickets go.</summary>
    public Guid BacklogId { get; set; }

    public Guid WorkflowId { get; set; }

    /// <summary>Empty is every repository of the project.</summary>
    public List<Guid> RepositoryIds { get; set; } = [];

    /// <summary>What makes it due: an event, or the start or end of a cycle.</summary>
    public string On { get; set; } = "schedule";

    public string? Cron { get; set; }

    public string? Zone { get; set; }

    /// <summary>Id of a step type that says without AI whether there is anything to do; null does it each time.</summary>
    public string? CheckStep { get; set; }

    /// <summary>The fields of the check.</summary>
    public Dictionary<string, string> CheckWith { get; set; } = [];

    public bool IsOn { get; set; } = true;

    /// <summary>Up to where it was looked at; null learns first how things stand.</summary>
    public string? Mark { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string? UpdatedBy { get; set; }

    public List<RecurringTurn> Turns { get; set; } = [];
}

/// <summary>How the work stands in one repository.</summary>
public sealed class RecurringTurn
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid WorkId { get; set; }

    public Guid RepositoryId { get; set; }

    /// <summary>It is due and not done yet; being due twice is once.</summary>
    public bool IsDue { get; set; }

    /// <summary>When something last happened here.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>What happened, or what it waits for.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>The last ticket.</summary>
    public Guid? ItemId { get; set; }
}
