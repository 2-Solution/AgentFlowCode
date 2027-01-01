namespace AgentFlowCode.Application.Execution;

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
    string id, SystemSpec spec, RunDossier dossier, ICodingAgents agents, IPullRequests pullRequests, SystemStepOptions options)
    : Executor<FlowMessage, FlowMessage>(id)
{
    private int failures;

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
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

                dossier.CheckedCommit = commit;
                return this.Done($"The checks passed for {Short(commit)}.");

            case SystemOperation.OpenPullRequest:
                if (commit == worktree.BaseCommit)
                {
                    throw new InvalidOperationException($"Step '{this.Id}': there is no change to open a pull request for.");
                }

                var (title, body) = dossier.PullRequestText();
                dossier.PullRequest = await pullRequests.OpenAsync(repository, worktree, title, body, cancellationToken);
                return this.Done($"Pull request for {Short(commit)}: {dossier.PullRequest.Url}");

            case SystemOperation.AwaitChecks:
                var report = await this.AwaitChecksAsync(repository, commit, cancellationToken);
                return report.State == CheckState.Failed
                    ? this.Failed($"Checks of the pull request failed for {Short(commit)}.", report.Details)
                    : this.Done(report.State == CheckState.None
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
                return this.Done($"Merged {Short(commit)}: {this.PullRequest.Url}");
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

    private FlowMessage Done(string text) => new(this.Id, text) { Decision = FindingsDecision.Continue };

    private FlowMessage Failed(string summary, string output)
    {
        this.failures++;
        if (spec.OnFailure is null || this.failures > spec.MaxLoops)
        {
            throw new InvalidOperationException($"{summary} {output}".Trim());
        }

        return new FlowMessage(this.Id, $"{summary} Fix the cause (round {this.failures} of {spec.MaxLoops}).\n\n{output}")
        {
            Decision = FindingsDecision.Loop,
            IsFollowUp = true,
        };
    }

    private static string Short(string commit) => commit.Length > 10 ? commit[..10] : commit;
}
