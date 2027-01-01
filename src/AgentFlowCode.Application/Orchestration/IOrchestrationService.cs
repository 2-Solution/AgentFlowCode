namespace AgentFlowCode.Application.Orchestration;

using AgentFlowCode.Domain;

/// <summary>
/// Starts runs of declarative workflows and answers their questions.
/// </summary>
public interface IOrchestrationService
{
    /// <summary>Starts a new run of the task's workflow definition.</summary>
    Task<WorkflowRun> StartRunAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Answers an open question of a run and continues the workflow. For a
    /// choice question the answer must be one of the declared choices; for a
    /// free-text question it is the typed answer (trimmed, non-empty,
    /// at most <see cref="InvalidQuestionAnswerException.MaxLength"/> chars,
    /// ADR 0024).
    /// </summary>
    Task<AgentQuestion> AnswerQuestionAsync(
        Guid runId, Guid questionId, string answer, CancellationToken cancellationToken = default);
}
