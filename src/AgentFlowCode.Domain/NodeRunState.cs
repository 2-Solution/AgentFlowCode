namespace AgentFlowCode.Domain;

/// <summary>
/// Lifecycle state of a single node (agent step) within a workflow run.
/// </summary>
public enum NodeRunState
{
    Pending,
    Running,
    WaitingForUser,
    Completed,
    Failed,
}
