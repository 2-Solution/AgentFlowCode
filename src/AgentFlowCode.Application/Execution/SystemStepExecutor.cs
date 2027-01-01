namespace AgentFlowCode.Application.Execution;

using System.Text.Json;
using AgentFlowCode.Application.WorkflowModeling;
using Microsoft.Agents.AI.Workflows;

/// <summary>Times of the steps that wait for a code host.</summary>
public sealed record SystemStepOptions(TimeSpan PollInterval, TimeSpan NoCheckGrace, TimeSpan CheckTimeout)
{
    public static readonly SystemStepOptions Default = new(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(60));
}

/// <summary>
/// A step with fixed rules (ADR 0035): the system runs the checks, pushes,
/// opens and merges the pull request. No agent decides here, and no agent
/// gets the token this needs.
/// </summary>
internal sealed class SystemStepExecutor(
    string id, SystemSpec spec, StepFlow flow, RunDossier dossier, ICodingAgents agents, IPullRequests pullRequests, SystemStepOptions options)
    : Executor<FlowMessage, FlowMessage>(id)
{
    private int failures;

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var briefing = $"run: {spec.Operation}\n{string.Join('\n', spec.Commands)}".TrimEnd();
        var outcome = JsonSerializer.Deserialize<Outcome>(await dossier.RunStepAsync(
            this.Id, briefing, async () => JsonSerializer.Serialize(await this.WorkAsync(cancellationToken))))!;

        // Set here, not in the work: a step from the journal has them, too.
        dossier.CheckedCommit = outcome.CheckedCommit ?? dossier.CheckedCommit;
        dossier.PullRequest = outcome.PullRequest ?? dossier.PullRequest;
        if (!outcome.Failed)
        {
            return new FlowMessage(this.Id, outcome.Text) { Decision = FindingsDecision.Continue };
        }

        if (outcome.GaveUp)
        {
            return new FlowMessage(this.Id, $"{outcome.Text} The automatic rounds are used up.\n\n{outcome.Output}") { Decision = FindingsDecision.GiveUp };
        }

        this.failures++;
        return new FlowMessage(this.Id, $"{outcome.Text} Fix the cause (round {this.failures} of {spec.MaxLoops}).\n\n{outcome.Output}")
        {
            Decision = FindingsDecision.Loop,
            IsFollowUp = true,
        };
    }

    /// <summary>What a step ended with, as the journal keeps it.</summary>
    private sealed record Outcome(string Text, string? Output = null, bool Failed = false, string? CheckedCommit = null, PullRequest? PullRequest = null, bool GaveUp = false);

    private async Task<Outcome> WorkAsync(CancellationToken cancellationToken)
    {
        var repository = dossier.Repository
            ?? throw new InvalidOperationException($"Step '{this.Id}' needs a repository: add a local git repository to the project of the task.");
        var worktree = await agents.OpenWorktreeAsync(repository, cancellationToken);
        var commit = await agents.HeadAsync(worktree, cancellationToken);

        switch (spec.Operation)
        {
            case SystemOperation.Checks:
                var result = await agents.RunCommandsAsync(worktree, spec.Commands, cancellationToken);
                if (!result.Passed)
                {
                    return this.Failed($"The checks failed for {Short(commit)}.", result.Output);
                }

                return new Outcome($"The checks passed for {Short(commit)}.", CheckedCommit: commit);

            case SystemOperation.OpenPullRequest:
                if (commit == worktree.BaseCommit)
                {
                    throw new InvalidOperationException($"Step '{this.Id}': there is no change to open a pull request for.");
                }

                var (title, body) = dossier.PullRequestText();
                var opened = await pullRequests.OpenAsync(repository, worktree, title, body, cancellationToken);
                return new Outcome($"Pull request for {Short(commit)}: {opened.Url}", PullRequest: opened);

            case SystemOperation.AwaitChecks:
                var report = await this.AwaitChecksAsync(repository, commit, cancellationToken);
                return report.State == CheckState.Failed
                    ? this.Failed($"Checks of the pull request failed for {Short(commit)}.", report.Details)
                    : new Outcome(report.State == CheckState.None
                        ? $"The code host has no checks for {Short(commit)}."
                        : $"All checks of the pull request passed for {Short(commit)}.");

            default:
                // The rule holds here, whatever the workflow did before: what is
                // merged is exactly the commit that passed. Waiting covers a
                // host that has not registered its checks yet.
                var last = await this.AwaitChecksAsync(repository, commit, cancellationToken);
                if (last.State == CheckState.Failed)
                {
                    throw new InvalidOperationException($"Merge refused: the checks of {Short(commit)} are not green ({last.State}). {last.Details}".Trim());
                }

                if (last.State == CheckState.None && dossier.CheckedCommit != commit)
                {
                    throw new InvalidOperationException($"Merge refused: nothing checked {Short(commit)}. Add a 'checks' step or a check at the code host.");
                }

                await pullRequests.MergeAsync(repository, this.PullRequest, commit, cancellationToken);
                return new Outcome($"Merged {Short(commit)}: {this.PullRequest.Url}");
        }
    }

    private PullRequest PullRequest => dossier.PullRequest
        ?? throw new InvalidOperationException($"Step '{this.Id}' needs a pull request; put a step with run: {SystemOperation.OpenPullRequest} before it.");

    private async Task<CheckReport> AwaitChecksAsync(RunRepository repository, string commit, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (true)
        {
            var report = await pullRequests.ChecksAsync(repository, this.PullRequest, commit, cancellationToken);
            var waited = DateTimeOffset.UtcNow - started;
            if (report.State is CheckState.Passed or CheckState.Failed || (report.State == CheckState.None && waited >= options.NoCheckGrace))
            {
                return report;
            }

            if (waited >= options.CheckTimeout)
            {
                throw new InvalidOperationException($"Step '{this.Id}': the checks did not end within {options.CheckTimeout.TotalMinutes:0} minutes.");
            }

            await Task.Delay(options.PollInterval, cancellationToken);
        }
    }

    private Outcome Failed(string summary, string output) =>
        spec.OnFailure is not null && this.failures < spec.MaxLoops ? new Outcome(summary, output, Failed: true)
            : flow.OnGiveUp is not null ? new Outcome(summary, output, Failed: true, GaveUp: true)
            : throw new InvalidOperationException($"{summary} {output}".Trim());

    private static string Short(string commit) => commit.Length > 10 ? commit[..10] : commit;
}
