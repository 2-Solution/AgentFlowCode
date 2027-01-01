namespace AgentFlowCode.Application.Execution;

/// <summary>Turns the raw answer of an agent into the message it hands on.</summary>
internal static class AgentAnswer
{
    /// <param name="nodeId">Node of the agent.</param>
    /// <param name="answer">What the agent wrote, hand-over blocks included.</param>
    /// <param name="input">The message the agent was given.</param>
    /// <param name="mayPropose">True when the node takes the agent's own questions.</param>
    /// <param name="reviews">True when the next step consolidates the agent's findings.</param>
    /// <param name="role">Role of the agent.</param>
    /// <param name="dossier">Takes the result and the hand-over for the later steps (ADR 0033).</param>
    public static async ValueTask<FlowMessage> ReadAsync(
        string nodeId, string answer, FlowMessage input, bool mayPropose, bool reviews, string role, RunDossier? dossier, CancellationToken cancellationToken)
    {
        if (dossier?.Backlog is { } backlog && string.Equals(role, WorkflowModeling.StepCatalog.Triage, StringComparison.OrdinalIgnoreCase))
        {
            await backlog.ProposeAsync(answer, cancellationToken);
        }

        if (dossier?.Results is { } results && string.Equals(role, "designer", StringComparison.OrdinalIgnoreCase))
        {
            results.Write(dossier.RunId, nodeId, DesignFiles.Extract(answer));
        }

        if (dossier is { SplitsWork: true } && string.Equals(role, WorkflowModeling.StepCatalog.Orchestrator, StringComparison.OrdinalIgnoreCase))
        {
            dossier.Packages = WorkPackages.Read(answer);
        }

        (answer, var summary) = Handoff.Extract(answer);
        var message = Read(nodeId, answer, input, mayPropose, reviews);
        if (!message.AsksUser)
        {
            dossier?.AddResult(nodeId, role, message.Content, summary);
        }

        return message;
    }

    private static FlowMessage Read(string nodeId, string answer, FlowMessage input, bool mayPropose, bool reviews)
    {
        if (reviews)
        {
            var (review, verdict) = ReviewVerdict.Extract(answer);
            return new FlowMessage(nodeId, review) { Review = verdict };
        }

        if (!mayPropose || !input.MayAsk)
        {
            return new FlowMessage(nodeId, answer);
        }

        var (text, proposals, unreadable) = AgentQuestionProposal.Extract(answer);
        return new FlowMessage(nodeId, text)
        {
            Proposals = proposals,
            HasUnreadableQuestion = unreadable,
            Input = input.Content,
        };
    }
}
