namespace AgentFlowCode.Application.Execution;

using System.Text;
using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Aggregate join executor of a parallel block (ADR 0017): the fan-in
/// barrier edge feeds it one message per completed branch tail; until every
/// branch has reported it produces NO output (the MAF engine would forward
/// the returned message to the join successor otherwise), then it emits a
/// single combined message so the join successor runs exactly once after
/// all branches completed. The buffer is cleared after emitting so a review
/// loop that re-enters the fork starts a fresh round.
/// </summary>
/// <param name="id">Executor id (parallel block id + "#join").</param>
/// <param name="forkId">Node id of the parallel block (carried on the combined message).</param>
/// <param name="branchCount">Number of branches that must report before the join fires.</param>
internal sealed class FanInExecutor(string id, string forkId, int branchCount) : Executor<FlowMessage, FlowMessage>(id)
{
    private readonly object lockObject = new();
    private readonly List<FlowMessage> received = [];

    public override ValueTask<FlowMessage?> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        lock (this.lockObject)
        {
            this.received.Add(message);
            if (this.received.Count < branchCount)
            {
                // Waiting for the remaining branches: no output yet.
                return ValueTask.FromResult<FlowMessage?>(null);
            }

            var content = new StringBuilder();
            foreach (var part in this.received)
            {
                content.Append(part.Content).Append('\n');
            }

            var combined = new FlowMessage(forkId, content.ToString().TrimEnd())
            {
                Review = ReviewVerdict.Combine([.. this.received.Select(part => part.Review)]),
            };
            this.received.Clear();
            return ValueTask.FromResult<FlowMessage?>(combined);
        }
    }
}
