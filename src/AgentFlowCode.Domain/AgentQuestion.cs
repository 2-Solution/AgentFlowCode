namespace AgentFlowCode.Domain;

/// <summary>
/// A question a node asks the user while the run is waiting for input.
/// </summary>
public sealed class AgentQuestion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    /// <summary>Node that raised the question.</summary>
    public string NodeId { get; set; } = string.Empty;

    public string Prompt { get; set; } = string.Empty;

    /// <summary>Allowed answers as JSON array.</summary>
    public string ChoicesJson { get; set; } = "[]";

    public QuestionMode Mode { get; set; } = QuestionMode.Ask;

    /// <summary>
    /// Choice the agent recommends (ADR 0027), or null; always one of
    /// <see cref="ChoicesJson"/>. Null for older runs (column added later).
    /// </summary>
    public string? RecommendedChoice { get; set; }

    /// <summary>
    /// True when the question accepts a typed free-text answer besides the
    /// choices (ADR 0027). Questions without choices are free text by
    /// definition and do not need this flag.
    /// </summary>
    public bool AllowFreeText { get; set; }

    /// <summary>The given answer (a choice), once answered.</summary>
    public string? Answer { get; set; }

    public DateTimeOffset AskedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? AnsweredAt { get; set; }

    /// <summary>True when the answer was produced automatically (auto mode).</summary>
    public bool AutoAnswered { get; set; }
}
