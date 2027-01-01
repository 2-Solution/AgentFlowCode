namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Routes the answered choice of a question port: it receives the answer
/// string from the port and passes it on; the conditional switch attached to
/// this executor sends it to the loop target (e.g. "revise" back to the
/// implementer) or to the end executor.
/// </summary>
/// <param name="id">Executor id (node id + "#router").</param>
internal sealed class RouterExecutor(string id) : Executor<string, string>(id)
{
    public override ValueTask<string> HandleAsync(
        string message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(message);
    }
}
