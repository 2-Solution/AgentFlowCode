namespace AgentFlowCode.Application.Orchestration;

using AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// In-memory context of a live run: the MAF streaming-run handle, the canonical
/// run aggregate and bookkeeping for the pending question (human-in-the-loop).
/// </summary>
internal sealed class RunContext
{
    public required Guid RunId { get; init; }

    public required WorkflowGraph Graph { get; init; }

    public required Domain.WorkflowRun Run { get; init; }

    public Microsoft.Agents.AI.Workflows.StreamingRun? Handle { get; set; }

    /// <summary>The open external request while a question is unanswered.</summary>
    public Microsoft.Agents.AI.Workflows.ExternalRequest? PendingRequest { get; set; }

    public Guid? PendingQuestionId { get; set; }

    /// <summary>Serializes state mutations of the run aggregate.</summary>
    public SemaphoreSlim Lock { get; } = new(1, 1);

    public CancellationTokenSource Cts { get; } = new();

    /// <summary>Whether a consume loop is currently enumerating run events.</summary>
    public volatile bool Consuming;
}
