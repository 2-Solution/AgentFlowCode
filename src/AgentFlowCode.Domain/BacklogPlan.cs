namespace AgentFlowCode.Domain;

/// <summary>Who works on an item of a backlog.</summary>
public enum BacklogWorker
{
    Agents,
    Person,
}

/// <summary>What a triage proposed for a backlog, with the changes of a person (ADR 0046).</summary>
public sealed class BacklogProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    /// <summary>The answer of the agent; the same answer does not replace what a person changed.</summary>
    public string Source { get; set; } = string.Empty;

    public string EntriesJson { get; set; } = "[]";

    /// <summary>What the agent wanted but may not do, or what the system had to correct.</summary>
    public List<string> Notes { get; set; } = [];

    public string? ChangedBy { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }
}

/// <summary>One change of an item, or a refused one (ADR 0045).</summary>
public sealed class BacklogChange
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BacklogId { get; set; }

    public Guid ItemId { get; set; }

    public string ItemTitle { get; set; } = string.Empty;

    /// <summary>The run and its step; empty for a change by a person.</summary>
    public Guid? RunId { get; set; }

    public string By { get; set; } = string.Empty;

    /// <summary>What changed, such as "wave" or "state".</summary>
    public string What { get; set; } = string.Empty;

    public string? Before { get; set; }

    public string? After { get; set; }

    /// <summary>Why it was refused or did not reach the tracker; empty when all went well.</summary>
    public string? Problem { get; set; }

    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}
