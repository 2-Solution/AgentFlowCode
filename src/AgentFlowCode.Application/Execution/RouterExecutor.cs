namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Routes the answered choice of a question port: it receives the reply
///  from the port and passes it on; the conditional switch attached to
/// this executor sends it to the loop target (e.g. "revise" back to the
/// implementer) or to the end executor.
/// </summary>
/// <param name="id">Executor id (node id + "#router").</param>
internal sealed class RouterExecutor(string id) : Executor<QuestionReply, QuestionReply>(id)
{
    public override ValueTask<QuestionReply> HandleAsync(
        QuestionReply message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(message);
    }
}
