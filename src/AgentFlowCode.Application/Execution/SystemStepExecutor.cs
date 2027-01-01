namespace AgentFlowCode.Application.Execution;

using System.Text.Json;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.Agents.AI.Workflows;

/// <summary>Times of the steps that wait for a code host.</summary>
public sealed record SystemStepOptions(TimeSpan PollInterval, TimeSpan NoCheckGrace, TimeSpan CheckTimeout)
{
    /// <summary>How long a stage may take to answer after a deployment.</summary>
    public TimeSpan HealthTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public static readonly SystemStepOptions Default = new(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(60));
}

/// <summary>
/// A step with fixed rules (ADR 0035): the system runs the checks, pushes,
/// opens and merges the pull request. No agent decides here, and no agent
/// gets the token this needs.
/// </summary>
internal sealed class SystemStepExecutor(
    string id, SystemSpec spec, StepFlow flow, RunDossier dossier, ICodingAgents agents, IPullRequests pullRequests, StageTools? stages, SystemStepOptions options)
    : Executor<FlowMessage, FlowMessage>(id)
{
    private int failures;

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var briefing = $"run: {spec.Operation}{(spec.Stage is null ? string.Empty : $" on {spec.Stage}")}\n{string.Join('\n', spec.Commands)}".TrimEnd();
        var outcome = JsonSerializer.Deserialize<Outcome>(await dossier.RunStepAsync(
            this.Id, briefing, async () => JsonSerializer.Serialize(await this.WorkAsync(cancellationToken))))!;

        // Set here, not in the work: a step from the journal has them, too.
        dossier.CheckedCommit = outcome.CheckedCommit ?? dossier.CheckedCommit;
        dossier.PullRequest = outcome.PullRequest ?? dossier.PullRequest;
        dossier.IsMerged |= outcome.Merged;
        if (!outcome.Failed)
        {
            return new FlowMessage(this.Id, outcome.Text) { Decision = FindingsDecision.Continue };
        }

        if (outcome.GaveUp)
        {
            return new FlowMessage(this.Id, $"{outcome.Text} The automatic rounds are used up.\n\n{outcome.Output}") { Decision = FindingsDecision.GiveUp };
        }

        this.failures++;
        return new FlowMessage(this.Id, $"{outcome.Text}{(spec.Stage is null ? $" Fix the cause (round {this.failures} of {spec.MaxLoops})." : string.Empty)}\n\n{outcome.Output}")
        {
            Decision = FindingsDecision.Loop,
            IsFollowUp = true,
        };
    }

    /// <summary>What a step ended with, as the journal keeps it.</summary>
    private sealed record Outcome(string Text, string? Output = null, bool Failed = false, string? CheckedCommit = null, PullRequest? PullRequest = null, bool GaveUp = false, bool Merged = false);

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

            case SystemOperation.Deploy or SystemOperation.Rollback:
                return await this.ChangeStageAsync(repository, worktree, commit, cancellationToken);

            case SystemOperation.VerifyStage:
                return await this.VerifyStageAsync(commit, cancellationToken);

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
                return new Outcome($"Merged {Short(commit)}: {this.PullRequest.Url}", Merged: true);
        }
    }

    private async Task<Outcome> ChangeStageAsync(RunRepository repository, RunWorktree worktree, string commit, CancellationToken cancellationToken)
    {
        var (tools, stage, all) = await this.StageAsync(cancellationToken);
        var records = await tools.Store.ListRecordsAsync(stage.ProjectId, cancellationToken);
        var action = spec.Operation == SystemOperation.Rollback ? StageAction.Rollback : StageAction.Deploy;
        if (action == StageAction.Rollback)
        {
            commit = StageRules.LastGood(stage, records, notThis: commit)
                ?? throw new InvalidOperationException($"No earlier commit passed '{stage.Name}'; there is nothing to go back to.");
        }

        if (StageRules.WhyNot(stage, all, records, action, commit, dossier.Approval) is { } reason)
        {
            throw new InvalidOperationException($"Refused: {reason}");
        }

        var branch = dossier.IsMerged ? worktree.BaseBranch : dossier.PullRequest is null ? null : worktree.Branch;
        var result = await tools.Access.ChangeAsync(stage, new StageChange(action, commit, branch, repository, worktree), cancellationToken);
        await this.RecordAsync(tools, stage, action, commit, result.Passed, result.Output, cancellationToken);
        return result.Passed
            ? new Outcome($"{(action == StageAction.Rollback ? "Brought back" : "Deployed")} {Short(commit)} {(action == StageAction.Rollback ? "on" : "to")} '{stage.Name}'.", result.Output)
            : this.Failed($"'{stage.Name}' did not take {Short(commit)}.", result.Output);
    }

    private async Task<Outcome> VerifyStageAsync(string commit, CancellationToken cancellationToken)
    {
        var (tools, stage, _) = await this.StageAsync(cancellationToken);
        var current = StageRules.Current(stage, await tools.Store.ListRecordsAsync(stage.ProjectId, cancellationToken));
        StageStatus status;
        if (current is not null && current.Commit != commit)
        {
            status = new StageStatus(false, current.Commit, $"another run brought {Short(current.Commit)} there.");
        }
        else
        {
            var started = DateTimeOffset.UtcNow;
            while (true)
            {
                status = await tools.Access.LookAsync(stage, cancellationToken);
                if (status.IsHealthy is null)
                {
                    throw new InvalidOperationException($"'{stage.Name}' has no address to look at.");
                }

                if (status.IsHealthy == true && !StageRules.IsVersion(status.Version, commit))
                {
                    status = status with { IsHealthy = false, Details = $"runs {status.Version}, not {Short(commit)}" };
                }

                if (status.IsHealthy == true || DateTimeOffset.UtcNow - started >= options.HealthTimeout)
                {
                    break;
                }

                await Task.Delay(options.PollInterval, cancellationToken);
            }
        }

        await this.RecordAsync(tools, stage, StageAction.Verify, commit, status.IsHealthy == true, status.Details, cancellationToken);
        return status.IsHealthy == true
            ? new Outcome($"'{stage.Name}' {status.Details}{(status.Version is null ? string.Empty : $" and runs {Short(commit)}")}.")
            : this.Failed($"'{stage.Name}' is not in order with {Short(commit)}.", status.Details);
    }

    private async Task<(StageTools Tools, ProjectStage Stage, IReadOnlyList<ProjectStage> All)> StageAsync(CancellationToken cancellationToken)
    {
        if (stages is null || dossier.ProjectId is not { } projectId)
        {
            throw new InvalidOperationException($"Step '{this.Id}' needs a project with stages.");
        }

        var all = await stages.Store.ListAsync(projectId, cancellationToken);
        var stage = all.FirstOrDefault(s => string.Equals(s.Name, spec.Stage, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"The project has no stage '{spec.Stage}'; it has: {(all.Count == 0 ? "none" : string.Join(", ", all.Select(s => s.Name)))}.");
        return (stages, stage, all);
    }

    private Task RecordAsync(
        StageTools tools, ProjectStage stage, StageAction action, string commit, bool succeeded, string details, CancellationToken cancellationToken) =>
        tools.Store.AddRecordAsync(
            new StageRecord
            {
                StageId = stage.Id,
                RunId = dossier.Repository!.RunId,
                TaskId = dossier.TaskId,
                TaskTitle = dossier.Title,
                Action = action,
                Commit = commit,
                Succeeded = succeeded,
                Details = details.Length > 1000 ? "…" + details[^1000..] : details,
                ApprovedBy = action == StageAction.Deploy ? dossier.Approval?.Name : null,
            },
            cancellationToken);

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
