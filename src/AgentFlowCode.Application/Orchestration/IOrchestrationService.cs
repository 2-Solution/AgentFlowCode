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
    /// choice question the answer must be one of the declared choices; a
    /// question without choices (ADR 0024) and a choice question with the
    /// free-text fallback (ADR 0029) take the typed answer (trimmed,
    /// non-empty, at most <see cref="InvalidQuestionAnswerException.MaxLength"/>
    /// chars).
    /// </summary>
    Task<AgentQuestion> AnswerQuestionAsync(
        Guid runId, Guid questionId, string answer, string? answeredBy = null, Guid? answeredById = null, CancellationToken cancellationToken = default);

    /// <summary>Goes on with an interrupted or failed run (ADR 0039).</summary>
    Task ResumeRunAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>The repository a run works in; null when it has none.</summary>
    Task<Execution.RunRepository?> RepositoryOfAsync(Guid runId, CancellationToken cancellationToken = default);
}
