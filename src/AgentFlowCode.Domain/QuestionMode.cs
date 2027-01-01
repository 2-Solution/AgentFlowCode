namespace AgentFlowCode.Domain;

/// <summary>
/// Defines how a question raised by a node is handled.
/// </summary>
public enum QuestionMode
{
    /// <summary>Answer immediately with the default choice; no human interaction.</summary>
    Auto,

    /// <summary>Wait for a human answer through the UI/API before continuing.</summary>
    Ask,

    /// <summary>Park the run until a human answers; the run is paused meanwhile.</summary>
    Pause,
}
