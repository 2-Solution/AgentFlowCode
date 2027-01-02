namespace AgentFlowCode.Domain;

/// <summary>How the AI should help a person, as a sentence they can change (ADR 0069).</summary>
public sealed class HelpRule
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    /// <summary>Name of a rule everybody begins with; for an own one its id.</summary>
    public string Key { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    /// <summary>The sentence before the last change, to take it back.</summary>
    public string? Before { get; set; }

    public bool IsOn { get; set; } = true;

    public int Order { get; set; }
}

/// <summary>Something the AI says by itself, because a fact matters by a rule of the person.</summary>
public sealed class Hint
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    /// <summary>The fact it is about, as the system names it.</summary>
    public string Signal { get; set; } = string.Empty;

    /// <summary>The page the fact is on, as a path.</summary>
    public string Page { get; set; } = "/";

    public Guid RuleId { get; set; }

    /// <summary>The rule as it was then.</summary>
    public string Rule { get; set; } = string.Empty;

    public HintWeight Weight { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>What a yes does; null when there is nothing to do by itself.</summary>
    public string? Tool { get; set; }

    public string ArgumentsJson { get; set; } = "{}";

    /// <summary>Names and values, written by the system and not by the AI.</summary>
    public string EffectJson { get; set; } = "[]";

    public HintState State { get; set; } = HintState.Open;

    public string? Problem { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? DecidedAt { get; set; }
}

public enum HintWeight
{
    /// <summary>Marked where it is.</summary>
    Small,

    /// <summary>On the dashboard.</summary>
    Important,

    /// <summary>On every page.</summary>
    Risk,
}

public enum HintState
{
    Open,
    Running,
    Yes,
    No,

    /// <summary>The fact is no longer true.</summary>
    Over,
}

/// <summary>Whether the AI may speak up for a person, and what it looked at last.</summary>
public sealed class HelpLook
{
    public Guid UserId { get; set; }

    public bool IsOn { get; set; } = true;

    public DateTimeOffset? At { get; set; }

    /// <summary>The inference server that judged.</summary>
    public string? Model { get; set; }

    /// <summary>The facts it got, one per line.</summary>
    public string Seen { get; set; } = string.Empty;

    public string? Problem { get; set; }
}

/// <summary>Something person and AI both know: about a project, or about the person (ADR 0069).</summary>
public sealed class KnownFact
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Null when it is about the person.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Null when it is about a project.</summary>
    public Guid? UserId { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Where it came from, in words.</summary>
    public string Source { get; set; } = string.Empty;

    public string? SavedBy { get; set; }

    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A thing that is there although nothing is set up with it: a laptop, a phone, a server (ADR 0070).</summary>
public sealed class Device
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public DeviceKind Kind { get; set; } = DeviceKind.Server;

    /// <summary>A URL, or a host with a port; null when nothing asks whether it is there.</summary>
    public string? Address { get; set; }

    /// <summary>How people get to it, in their words.</summary>
    public string? Access { get; set; }

    /// <summary>What it is connected with: other devices.</summary>
    public List<Guid> ConnectedWith { get; set; } = [];

    public string? SavedBy { get; set; }
}

public enum DeviceKind
{
    Server,
    Computer,
    Phone,
    Service,
}

/// <summary>Since when something can be reached, or not any more.</summary>
public sealed class ReachMark
{
    /// <summary>"stage:", "connection:" or "device:" and the id.</summary>
    public string Key { get; set; } = string.Empty;

    public DateTimeOffset? LastReached { get; set; }

    /// <summary>The first look that failed after the last that did not; null while it answers.</summary>
    public DateTimeOffset? MissingSince { get; set; }

    /// <summary>On how many different days it answered.</summary>
    public int Days { get; set; }
}
