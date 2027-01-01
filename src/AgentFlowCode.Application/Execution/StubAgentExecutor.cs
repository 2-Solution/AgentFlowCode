namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Deterministic stub "agent" for the first slice: no LLM or CLI call, it
/// produces a predictable output from the incoming message. Real harnesses
/// (e.g. a headless CLI agent) will replace this behind the same executor
/// contract in a later slice (see docs/adr/0008-agent-adapters.md).
/// </summary>
internal sealed class StubAgentExecutor : Executor<FlowMessage, FlowMessage>
{
    private readonly string role;
    private readonly string harness;
    private readonly bool proposesChoices;
    private readonly bool reviews;
    private readonly StubAgentOptions options;
    private readonly RunDossier? dossier;
    private int round;

    /// <param name="id">Executor id, equal to the workflow node id.</param>
    /// <param name="role">Agent role (architect, implementer, ...).</param>
    /// <param name="harness">Agent harness identifier (currently: stub).</param>
    /// <param name="proposesChoices">True when the node's question takes the agent's own options (ADR 0029).</param>
    /// <param name="reviews">True when the next step consolidates the agent's findings (ADR 0031).</param>
    /// <param name="options">Delay and review behaviour; none by default.</param>
    /// <param name="dossier">What the run knows (ADR 0033).</param>
    public StubAgentExecutor(
        string id, string role, string harness, bool proposesChoices = false, bool reviews = false, StubAgentOptions? options = null,
        RunDossier? dossier = null)
        : base(id)
    {
        this.role = role;
        this.harness = harness;
        this.proposesChoices = proposesChoices;
        this.reviews = reviews;
        this.dossier = dossier;
        this.options = options ?? new StubAgentOptions(TimeSpan.Zero);
    }

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        // The end of the input holds the latest answer; a stub quotes what it
        // got, so an uncapped quote would grow with every step of the run.
        var quoted = message.Content.Length <= MaxQuote ? message.Content : "…" + message.Content[^MaxQuote..];
        var content = $"[{this.role}/{this.harness}] {this.role} handled '{quoted}'.";

        // Same hand-over as a real agent: questions and findings travel as
        // blocks in the answer and are taken out again. The stub has one open
        // point about a new requirement and none once it got an answer.
        if (this.proposesChoices && !message.IsFollowUp)
        {
            content += $"\n\n{StubProposal.ToBlock()}";
        }

        if (this.dossier?.Backlog is { } backlog && string.Equals(this.role, WorkflowModeling.StepCatalog.Triage, StringComparison.OrdinalIgnoreCase))
        {
            content += "\n\n" + Backlogs.BacklogPlan.StubPlan(backlog.Briefing);
        }

        if (string.Equals(this.role, "designer", StringComparison.OrdinalIgnoreCase))
        {
            content += "\n\n```design screen.html\n<!doctype html><title>Screen</title><h1>Example screen</h1><p>Written by the stand-in, not by an agent.</p>\n```";
        }

        if (this.reviews)
        {
            this.round++;
            content += $"\n\n{new ReviewVerdict(this.round <= this.options.BlockingReviewRounds ? [StubFinding] : []).ToBlock()}";
        }

        async Task<string> Work()
        {
            await Task.Delay(this.options.Delay, cancellationToken);
            return content;
        }

        content = this.dossier is null ? await Work() : await this.dossier.RunStepAsync(NodeId, this.dossier.BriefFor(NodeId, message), Work);
        return await AgentAnswer.ReadAsync(NodeId, content, message, this.proposesChoices, this.reviews, this.role, this.dossier, cancellationToken);
    }

    private const int MaxQuote = 1000;

    private static readonly ReviewFinding StubFinding = new(
        "Error path is not covered", "A failing call leaves the record half written; handle it and add a test.", Blocking: true);

    private static readonly AgentQuestionProposal StubProposal = new(
        "How far should this requirement go?",
        [
            new("Smallest complete change", "Meets the requirement and nothing else; quick to review and easy to revert."),
            new("Include adjacent cleanup", "Also tidies the code the change touches; a larger diff to review."),
            new("Investigate first", "Reports findings and risks before any code is written."),
        ],
        "Smallest complete change");

    private string NodeId => this.Id;
}
