namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Terminal executor of a workflow with questions: receives the answered
/// choice and yields it as the workflow output. For workflows without
/// questions the output is taken from the last agent node instead.
/// </summary>
internal sealed class EndExecutor() : Executor<string, string>("output")
{
    public override async ValueTask<string> HandleAsync(
        string message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        await context.YieldOutputAsync(message, cancellationToken);
        return message;
    }
}
