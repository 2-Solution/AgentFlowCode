namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Application.WorkflowModeling;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.FileSystemGlobbing;

/// <summary>The backlog item of a run, as far as a decision looks at it.</summary>
public sealed record RunItem(string Type, IReadOnlyList<string> Labels);

/// <summary>A file of the change and how many lines changed.</summary>
public sealed record ChangedFile(string Path, int Lines);

/// <summary>Picks the way on by facts, without an agent (ADR 0042). The message goes on unchanged.</summary>
internal sealed class DecisionExecutor(string id, StepFlow flow, RunDossier dossier, ICodingAgents? agents) : Executor<FlowMessage, FlowMessage>(id)
{
    /// <summary>Route of the "else".</summary>
    public const int Else = -1;

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var briefing = string.Join('\n', flow.Cases.Select(c => $"{c.Label} -> {c.To}"));
        var answer = await dossier.RunStepAsync(this.Id, briefing, () => this.DecideAsync(message, cancellationToken));

        // The journal keeps "2: reason"; a resumed run takes the same way.
        return message with { Route = int.Parse(answer[..answer.IndexOf(':')], System.Globalization.CultureInfo.InvariantCulture) - 1 };
    }

    private async Task<string> DecideAsync(FlowMessage message, CancellationToken cancellationToken)
    {
        IReadOnlyList<ChangedFile>? files = null;
        async Task<IReadOnlyList<ChangedFile>> FilesAsync() => files ??= dossier.Repository is null || agents is null
            ? throw new InvalidOperationException($"Step '{this.Id}' looks at changed files and needs a repository.")
            : await agents.ChangedFilesAsync(await agents.OpenWorktreeAsync(dossier.Repository, cancellationToken), cancellationToken);

        for (var i = 0; i < flow.Cases.Count; i++)
        {
            var (when, value, to) = flow.Cases[i];
            var fits = when switch
            {
                DecisionSubject.Answer => Same(dossier.LastAnswer, value),
                DecisionSubject.Findings => Same(message.Review is { } review ? review.Blocking.Any() || review.IsIncomplete ? "blocking" : "none" : "blocking", value),
                DecisionSubject.Label => dossier.Item?.Labels.Contains(value, StringComparer.OrdinalIgnoreCase) ?? false,
                DecisionSubject.Type => Same(dossier.Item?.Type, value),
                DecisionSubject.Result => value.Split('=', 2) is [var name, var expected] && StepValue.Same(dossier.StepResults.GetValueOrDefault(name.Trim()), expected),
                DecisionSubject.Files => (await FilesAsync()).Any(f => Fits(value, f)),
                DecisionSubject.OnlyFiles => await FilesAsync() is { Count: > 0 } all && all.All(f => Fits(value, f)),
                DecisionSubject.Size => (await FilesAsync()).Sum(f => f.Lines) >= int.Parse(value, System.Globalization.CultureInfo.InvariantCulture),
                _ => throw new InvalidOperationException($"Step '{this.Id}' looks at '{when}', which is unknown."),
            };
            if (fits)
            {
                return $"{i + 1}: {flow.Cases[i].Label}, so the run goes on with {to}.";
            }
        }

        return "0: no case fits, so the run takes the else way.";
    }

    private static bool Fits(string pattern, ChangedFile file) =>
        new Matcher().AddInclude(pattern).Match(file.Path).HasMatches;

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Gives a step a time limit and turns its failure into a message, so the workflow can go another way.</summary>
internal sealed class GuardExecutor(Executor<FlowMessage, FlowMessage> step, StepFlow flow, RunJournal? journal) : Executor<FlowMessage, FlowMessage>(step.Id)
{
    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (flow.TimeoutMinutes is { } minutes)
        {
            limit.CancelAfter(TimeSpan.FromMinutes(minutes));
        }

        try
        {
            try
            {
                return await step.HandleAsync(message, context, limit.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && limit.IsCancellationRequested)
            {
                throw new InvalidOperationException($"Step '{this.Id}' did not end within {flow.TimeoutMinutes} minutes.");
            }
        }
        catch (Exception e) when (flow.OnFailure is not null && e is not OperationCanceledException)
        {
            await (journal?.KeepFailureAsync(this.Id, e.Message) ?? Task.CompletedTask);
            return new FlowMessage(this.Id, $"Step '{this.Id}' failed: {e.Message}\n\n{message.Content}") { Decision = FindingsDecision.GiveUp };
        }
    }
}
