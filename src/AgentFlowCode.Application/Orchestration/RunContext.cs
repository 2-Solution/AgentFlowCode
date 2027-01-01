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

    /// <summary>What every agent of the run has to know (ADR 0033).</summary>
    public required Execution.RunDossier Dossier { get; init; }

    public Microsoft.Agents.AI.Workflows.StreamingRun? Handle { get; set; }

    /// <summary>The open external request while a question is unanswered.</summary>
    public Microsoft.Agents.AI.Workflows.ExternalRequest? PendingRequest { get; set; }

    public Guid? PendingQuestionId { get; set; }

    /// <summary>The message of the step that asks.</summary>
    public Execution.FlowMessage? AskingMessage { get; set; }

    /// <summary>The agent's questions still to ask, one after the other (ADR 0031).</summary>
    public Queue<Execution.AgentQuestionProposal> OpenProposals { get; } = new();

    /// <summary>The questions of the current request that have their answer.</summary>
    public List<Domain.AgentQuestion> Answered { get; } = [];

    /// <summary>Starts and ends of steps that are known already and only played again (ADR 0039).</summary>
    public Dictionary<(string NodeId, string Type), int> Replayed { get; } = [];

    /// <summary>Questions of a resumed run, in the order they were asked.</summary>
    public System.Collections.Immutable.ImmutableList<Domain.AgentQuestion> KnownQuestions { get; set; } = [];

    /// <summary>Takes one known event of a step; false when this one is new.</summary>
    public bool TakeReplayed(string nodeId, string type)
    {
        if (this.Replayed.GetValueOrDefault((nodeId, type)) is var left && left <= 0)
        {
            return false;
        }

        this.Replayed[(nodeId, type)] = left - 1;
        return true;
    }

    /// <summary>Serializes state mutations of the run aggregate.</summary>
    public SemaphoreSlim Lock { get; } = new(1, 1);

    public CancellationTokenSource Cts { get; } = new();

    /// <summary>Whether a consume loop is currently enumerating run events.</summary>
    public volatile bool Consuming;
}
