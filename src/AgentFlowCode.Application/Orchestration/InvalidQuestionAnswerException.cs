namespace AgentFlowCode.Application.Orchestration;

/// <summary>
/// Thrown when a submitted free-text answer is not usable (empty, only
/// whitespace or over the length cap; mapped to HTTP 400). Invalid choice
/// answers use <see cref="InvalidQuestionChoiceException"/>.
/// </summary>
public sealed class InvalidQuestionAnswerException : Exception
{
    /// <summary>Maximum accepted length of a free-text answer (mirrors AgentFlow's answer cap).</summary>
    public const int MaxLength = 4000;

    public InvalidQuestionAnswerException(string message)
        : base(message)
    {
    }
}
