namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Terminal executor of a workflow with questions: receives the last
/// message and yields its answer as the workflow output. For workflows without
/// questions the output is taken from the last agent node instead.
/// </summary>
internal sealed class EndExecutor() : Executor<FlowMessage, string>("output")
{
    public override async ValueTask<string> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var output = message.Answer ?? message.Content;
        await context.YieldOutputAsync(output, cancellationToken);
        return output;
    }
}
