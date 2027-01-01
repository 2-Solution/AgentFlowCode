namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Hands its message on unchanged: a step without an agent (an approval, the
/// terminal step) and the point where the ways out of a question meet.
/// </summary>
/// <param name="id">Executor id.</param>
/// <param name="approvalOf">Set for an approval: what passes here is the plan of the run (ADR 0033).</param>
internal sealed class PassExecutor(string id, RunDossier? approvalOf = null) : Executor<FlowMessage, FlowMessage>(id)
{
    public override ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        approvalOf?.SetPlan(this.Id, message.Content);
        return ValueTask.FromResult(message);
    }

    /// <summary>The person sent the plan back; it is no longer the one to work by.</summary>
    public void Withdraw() => approvalOf?.SetPlan(this.Id, null);
}
