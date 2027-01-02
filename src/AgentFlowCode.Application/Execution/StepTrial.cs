namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;

/// <param name="Changes">Files the step changed, as git lists them.</param>
public sealed record StepTrialResult(bool Passed, string Output, IReadOnlyDictionary<string, string> Results, string Changes);

/// <summary>Runs a step type once in a copy of a repository that is thrown away afterwards (ADR 0066).</summary>
public sealed class StepTrial(ICodingAgents agents, IInferenceSystemRegistry inference, IInferenceClientFactory clients)
{
    /// <summary>A person waits in front of it.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(80);

    public async Task<StepTrialResult> RunAsync(StepDefinition type, IReadOnlyDictionary<string, string> with, RunRepository repository, CancellationToken cancellationToken, TimeSpan? atMost = null)
    {
        if (agents.WhyUnavailable(null) is { } reason)
        {
            throw new InvalidOperationException($"No step can run: {reason}");
        }

        AskModel? ask = null;
        if (type.AsksModel && await inference.GetDefaultAsync(cancellationToken) is { } server)
        {
            ask = (system, user, token) => InferenceAgentExecutor.AskAsync(server, clients.Create(server), type.Id, system, user, token);
        }

        var worktree = await agents.OpenWorktreeAsync(repository, cancellationToken);
        try
        {
            var outcome = await new OwnStep(type.Id, type, agents, ask).RunAsync(worktree, with, new Dictionary<string, string>(), [], cancellationToken, atMost ?? Limit);
            return new StepTrialResult(outcome.Passed, outcome.Output, outcome.Results, await agents.CheckpointAsync(worktree, "trial", cancellationToken));
        }
        finally
        {
            await agents.RemoveRunAsync(worktree, CancellationToken.None);
        }
    }
}
