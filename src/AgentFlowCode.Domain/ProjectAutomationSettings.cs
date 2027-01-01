namespace AgentFlowCode.Domain;

/// <summary>
/// When the task attached to a backlog item starts processing (ADR 0023):
/// Manual keeps the task in the created state until someone starts it;
/// Automatic starts a run right away through the existing orchestration
/// start path.
/// </summary>
public enum TaskStartMode
{
    Manual,

    Automatic,
}

/// <summary>
/// Lifecycle of the task attached to a backlog item (ADR 0023): Created
/// (waiting, StartMode Manual or a failed automatic start) and Started
/// (a run was started through the orchestration). Further run progress is
/// the run aggregate's state, not the task's.
/// </summary>
public enum TaskItemState
{
    Created,

    Started,
}

/// <summary>
/// Project-level automation rules (ADR 0023): whether new backlog items
/// get a task attached by default, which internal item state qualifies,
/// and whether the attached task starts processing automatically. The
/// automation only reads from external sources and creates local tasks;
/// nothing is ever written back (ADR 0016/0019).
/// </summary>
public sealed record ProjectAutomationSettings(
    bool AutoCreateTasks,
    BacklogItemState RequiredItemState,
    TaskStartMode StartMode)
{
    /// <summary>Defaults: every issue becomes a task (AutoCreateTasks on),
    /// open items qualify, processing waits for a manual start. Manual is
    /// the safe default — "unmittelbar zur Abarbeitung" is a project's
    /// explicit choice of Automatic, not a silent default.</summary>
    public static ProjectAutomationSettings Default { get; } =
        new(true, BacklogItemState.Open, TaskStartMode.Manual);
}
