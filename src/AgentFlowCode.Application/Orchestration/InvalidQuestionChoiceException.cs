namespace AgentFlowCode.Application.Orchestration;

/// <summary>
/// Thrown when a submitted answer is not a valid choice of the question
/// (mapped to HTTP 400). Run-state conflicts use <see cref="InvalidOperationException"/>
/// (mapped to HTTP 409).
/// </summary>
public sealed class InvalidQuestionChoiceException : Exception
{
    public InvalidQuestionChoiceException(string message)
        : base(message)
    {
    }
}
