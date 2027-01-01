namespace AgentFlowCode.Domain;

/// <summary>
/// Lifecycle state of a workflow run.
/// </summary>
public enum RunState
{
    Pending,
    Running,
    WaitingForUser,
    Paused,
    Completed,
    Failed,
}
