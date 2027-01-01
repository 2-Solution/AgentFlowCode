namespace AgentFlowCode.Application.Execution;

/// <summary>The user's decision on the way back into the workflow (ADR 0031).</summary>
/// <param name="Answer">The picked choice or the typed text; for agent questions every question with its answer.</param>
/// <param name="Loops">True when the answer takes the question's loop.</param>
/// <param name="Context">What the asking step had produced, for the step that goes on.</param>
/// <param name="Input">What an asking agent was given at first.</param>
/// <param name="IsAutomatic">True when no person answered.</param>
public sealed record QuestionReply(string Answer, bool Loops, string Context, string? Input = null, bool IsAutomatic = false);
