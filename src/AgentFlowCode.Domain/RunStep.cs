namespace AgentFlowCode.Domain;

/// <summary>
/// One execution of a step (ADR 0039): what it was given and what it answered.
/// With these a run goes on after a restart, and a person can read the context.
/// </summary>
public sealed class RunStep
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    public string NodeId { get; set; } = string.Empty;

    /// <summary>1 for the first execution of the step in this run.</summary>
    public int Number { get; set; }

    /// <summary>The whole briefing.</summary>
    public string Briefing { get; set; } = string.Empty;

    /// <summary>The answer as it came, with its blocks for hand-over, questions and findings.</summary>
    public string Answer { get; set; } = string.Empty;

    /// <summary>The step failed and the workflow went another way; the answer says why (ADR 0042).</summary>
    public bool IsFailed { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset CompletedAt { get; set; }
}
