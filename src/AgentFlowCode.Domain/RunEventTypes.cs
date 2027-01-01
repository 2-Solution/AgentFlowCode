namespace AgentFlowCode.Domain;

/// <summary>
/// Event types emitted during a run; streamed to clients via SignalR.
/// </summary>
public static class RunEventTypes
{
    public const string RunResumed = "RunResumed";

    public const string RunStarted = "RunStarted";
    public const string NodeStarted = "NodeStarted";
    public const string NodeCompleted = "NodeCompleted";
    public const string NodeFailed = "NodeFailed";
    public const string QuestionRaised = "QuestionRaised";
    public const string QuestionAnswered = "QuestionAnswered";
    public const string RunCompleted = "RunCompleted";
    public const string RunFailed = "RunFailed";
    public const string RunPaused = "RunPaused";
}
