namespace AgentFlowCode.Application.Execution;

/// <summary>
/// Message flowing between workflow executors. Carries the originating node
/// and the accumulated content.
/// </summary>
public sealed record FlowMessage(string NodeId, string Content)
{
    /// <summary>The option questions the agent needs answered before it can finish (ADR 0029, ADR 0031).</summary>
    public IReadOnlyList<AgentQuestionProposal> Proposals { get; init; } = [];

    /// <summary>True when the agent tried to ask but the question could not be read; the declared question applies.</summary>
    public bool HasUnreadableQuestion { get; init; }

    /// <summary>What the asking agent was given, so it can go on with the same task after the answer.</summary>
    public string? Input { get; init; }

    /// <summary>False when the receiving agent must finish without asking again (questions answered automatically).</summary>
    public bool MayAsk { get; init; } = true;

    /// <summary>True when the receiver continues earlier work: with the user's answers, feedback or review findings.</summary>
    public bool IsFollowUp { get; init; }

    /// <summary>The verdict of a review step, or null when the sender gave none (ADR 0031).</summary>
    public ReviewVerdict? Review { get; init; }

    /// <summary>What a consolidation step decided, or null for every other step (ADR 0031).</summary>
    public FindingsDecision? Decision { get; init; }

    /// <summary>The case a decision step took, or -1 for its else (ADR 0042).</summary>
    public int? Route { get; init; }

    /// <summary>Why the consolidation step needs a person; stands before the declared question.</summary>
    public string? Reason { get; init; }

    /// <summary>The user's answer this message carries on, if any.</summary>
    public string? Answer { get; init; }

    /// <summary>True when the agent is not done: it waits for answers.</summary>
    public bool AsksUser => this.Proposals.Count > 0 || this.HasUnreadableQuestion;
}
