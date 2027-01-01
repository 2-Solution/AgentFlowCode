namespace AgentFlowCode.Domain;

/// <summary>A line of the conversation of a person with the AI (ADR 0052).</summary>
public sealed class ConversationMessage
{
    public long Id { get; set; }

    public Guid UserId { get; set; }

    public bool FromPerson { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Parts of the app and questions that go with the text.</summary>
    public string? ExtrasJson { get; set; }

    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Something the AI would change. Nothing happens before the person says yes.</summary>
public sealed class Suggestion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    /// <summary>The message it was made with.</summary>
    public long MessageId { get; set; }

    public string Tool { get; set; } = string.Empty;

    public string ArgumentsJson { get; set; } = "{}";

    /// <summary>What a yes does, as names and values; written by the system and not by the AI.</summary>
    public string EffectJson { get; set; } = "[]";

    public SuggestionState State { get; set; } = SuggestionState.Open;

    /// <summary>Why it failed.</summary>
    public string? Problem { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum SuggestionState
{
    Open,
    Running,
    Done,
    Failed,
    Declined,
}
