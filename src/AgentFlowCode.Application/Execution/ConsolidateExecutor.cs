namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// System step that decides by the findings of the reviews before it
/// (YAML <c>question.byFindings</c>, ADR 0031), as AgentFlow's "Consolidate
/// Findings": no blocking findings continue, blocking ones loop back, and a
/// person decides once the rounds are used up or a verdict is missing. No
/// agent is called.
/// </summary>
/// <param name="id">Executor id, equal to the workflow node id.</param>
/// <param name="maxLoops">How often the step loops back by itself.</param>
internal sealed class ConsolidateExecutor(string id, int maxLoops) : Executor<FlowMessage, FlowMessage>(id)
{
    private int round;

    public override ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        this.round++;
        var review = message.Review ?? new ReviewVerdict([], IsIncomplete: true);
        var blocking = review.Blocking.ToList();

        var (decision, summary) = (blocking.Count, review.IsIncomplete) switch
        {
            (> 0, _) when this.round <= maxLoops =>
                (FindingsDecision.Loop, $"Review round {this.round}: {Count(blocking)}, back to fix."),
            (> 0, _) =>
                (FindingsDecision.Ask, $"Review round {this.round}: still {Count(blocking)} ({Titles(blocking)}). The automatic rounds are used up."),
            (_, true) =>
                (FindingsDecision.Ask, $"Review round {this.round}: at least one review gave no readable verdict."),
            _ => (FindingsDecision.Continue, $"Review round {this.round}: no blocking findings, reviews passed."),
        };

        var content = string.Join("\n\n", new[] { summary, review.Describe(), message.Content }.Where(t => t.Length > 0));
        return ValueTask.FromResult(new FlowMessage(this.Id, content)
        {
            Decision = decision,
            IsFollowUp = decision == FindingsDecision.Loop,
            Reason = decision == FindingsDecision.Ask ? summary : null,
        });
    }

    private static string Count(List<ReviewFinding> blocking) =>
        blocking.Count == 1 ? "1 blocking finding" : $"{blocking.Count} blocking findings";

    private static string Titles(List<ReviewFinding> blocking)
    {
        var titles = string.Join("; ", blocking.Select(f => f.Title));
        return titles.Length <= 600 ? titles : titles[..600] + "…";
    }
}
