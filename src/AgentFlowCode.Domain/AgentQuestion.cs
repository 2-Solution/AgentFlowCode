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
    /// Choice the agent recommends (ADR 0029), or null; always one of
    /// <see cref="ChoicesJson"/>. Null for older runs (column added later).
    /// </summary>
    public string? RecommendedChoice { get; set; }

    /// <summary>
    /// True when the question accepts a typed free-text answer besides the
    /// choices (ADR 0029). Questions without choices are free text by
    /// definition and do not need this flag.
    /// </summary>
    public bool AllowFreeText { get; set; }

    /// <summary>
    /// The agent's reasoning per choice as a JSON object (label to text), or
    /// null when the choices came from the workflow (ADR 0029).
    /// </summary>
    public string? ChoiceDetailsJson { get; set; }

    /// <summary>The given answer (a choice or typed text), once answered.</summary>
    public string? Answer { get; set; }

    /// <summary>Name of the person who answered (ADR 0040).</summary>
    public string? AnsweredBy { get; set; }

    /// <summary>The user behind <see cref="AnsweredBy"/>; two people can have the same name.</summary>
    public Guid? AnsweredById { get; set; }

    public DateTimeOffset AskedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? AnsweredAt { get; set; }

    /// <summary>True when the answer was produced automatically (auto mode).</summary>
    public bool AutoAnswered { get; set; }
}
