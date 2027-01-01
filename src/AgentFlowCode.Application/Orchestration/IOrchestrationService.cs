namespace AgentFlowCode.Application.Orchestration;

using AgentFlowCode.Domain;

/// <summary>
/// Starts runs of declarative workflows and answers their questions.
/// </summary>
public interface IOrchestrationService
{
    /// <summary>Starts a new run of the task's workflow definition.</summary>
    Task<WorkflowRun> StartRunAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Answers an open question of a run and continues the workflow.</summary>
    Task<AgentQuestion> AnswerQuestionAsync(
        Guid runId, Guid questionId, string choice, CancellationToken cancellationToken = default);
}
