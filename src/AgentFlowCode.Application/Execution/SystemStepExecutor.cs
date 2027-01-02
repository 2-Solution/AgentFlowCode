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

    /// <summary>People answer slower than machines.</summary>
    public TimeSpan ReviewInterval { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan ReviewTimeout { get; init; } = TimeSpan.FromDays(14);

    public static readonly SystemStepOptions Default = new(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(60));
}

/// <summary>
/// A step with fixed rules (ADR 0035): the system runs the checks, pushes,
/// opens and merges the pull request. No agent decides here, and no agent
/// gets the token this needs.
/// </summary>
internal sealed class SystemStepExecutor(
    string id, SystemSpec spec, StepFlow flow, RunDossier dossier, ICodingAgents agents, IPullRequests pullRequests, StageTools? stages, SystemStepOptions options, INotifier? notifier = null)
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
        dossier.Posted.UnionWith(outcome.Posted ?? []);
        if (!outcome.Failed)
        {
            return new FlowMessage(this.Id, outcome.Text) { Decision = FindingsDecision.Continue };
        }

        if (outcome.GaveUp)
        {
            return new FlowMessage(this.Id, $"{outcome.Text} The automatic rounds are used up.\n\n{outcome.Output}") { Decision = FindingsDecision.GiveUp };
        }

        this.failures++;
        return new FlowMessage(this.Id, $"{outcome.Text}{(spec.Stage is null && SystemOperation.NeedsRepository(spec.Operation) ? $" Fix the cause (round {this.failures} of {spec.MaxLoops})." : string.Empty)}\n\n{outcome.Output}")
        {
            Decision = FindingsDecision.Loop,
            IsFollowUp = true,
        };
    }

    /// <summary>What a step ended with, as the journal keeps it.</summary>
    private sealed record Outcome(string Text, string? Output = null, bool Failed = false, string? CheckedCommit = null, PullRequest? PullRequest = null, bool GaveUp = false, bool Merged = false,
        IReadOnlyList<string>? Posted = null);

    private async Task<Outcome> WorkAsync(CancellationToken cancellationToken)
    {
        if (spec.Operation == SystemOperation.Notify)
        {
            // Nobody would want a run to fail because a chat is down.
            var problem = notifier is null ? "the server has no channels" : await notifier.SendAsync(
                dossier.ProjectId, spec.Channel!, dossier.Title, dossier.PullRequest is { } pull ? $"{spec.Message}\n\n{pull.Url}" : spec.Message!, dossier.TaskId, cancellationToken);
            return new Outcome(problem is null ? $"Told '{spec.Channel}'." : $"'{spec.Channel}' was not told: {problem}.");
        }

        if (SystemOperation.IsOnBacklog(spec.Operation))
        {
            return await this.WorkOnBacklogAsync(cancellationToken);
        }

        var repository = dossier.Repository
            ?? throw new InvalidOperationException($"Step '{this.Id}' needs a repository: add a repository to the project of the task.");
        var worktree = await agents.OpenWorktreeAsync(repository, cancellationToken);
        var commit = await agents.HeadAsync(worktree, cancellationToken);

        switch (spec.Operation)
        {
            case SystemOperation.Checks:
                var result = await this.RunScriptAsync(worktree, null, cancellationToken);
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
                return new Outcome(opened.IsBranch ? $"Pushed {Short(commit)} as {opened.Url}; this repository has no pull requests." : $"Pull request for {Short(commit)}: {opened.Url}", PullRequest: opened);

            case SystemOperation.EndToEndTests:
                return await this.EndToEndAsync(worktree, commit, cancellationToken);

            case SystemOperation.LoadTest:
                return await this.LoadTestAsync(commit, cancellationToken);

            case SystemOperation.Deploy or SystemOperation.Rollback:
                return await this.ChangeStageAsync(repository, worktree, commit, cancellationToken);

            case SystemOperation.VerifyStage:
                return await this.VerifyStageAsync(commit, cancellationToken);

            case SystemOperation.AwaitReview:
                return await this.AwaitReviewAsync(repository, commit, cancellationToken);

            case SystemOperation.AwaitChecks:
                var report = await this.AwaitChecksAsync(repository, commit, cancellationToken);
                return report.State == CheckState.Failed
                    ? this.Failed($"Checks of the pull request failed for {Short(commit)}.", report.Details)
                    : new Outcome(report.State == CheckState.None
                        ? $"The code host has no checks for {Short(commit)}." + (dossier.CheckedCommit == commit ? string.Empty : " The system merges only what was checked: add a 'checks' step, or a check at the code host.")
                        : $"All checks of the pull request passed for {Short(commit)}.");

            default:
                if (dossier.IsMerged)
                {
                    return new Outcome($"{this.PullRequest.Url} is merged already.");
                }

                if (dossier.IsReviewed == false)
                {
                    throw new InvalidOperationException($"Merge refused: {Short(commit)} was changed after the last review. Put the review after the last step that changes files.");
                }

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

                await pullRequests.MergeAsync(repository with { BaseBranch = worktree.BaseBranch }, this.PullRequest, commit, cancellationToken);
                return new Outcome($"Merged {Short(commit)}: {this.PullRequest.Url}", Merged: true);
        }
    }

    private async Task<Outcome> WorkOnBacklogAsync(CancellationToken cancellationToken)
    {
        if (dossier.Backlog is not { } backlog)
        {
            return spec.Operation == SystemOperation.UpdateTicket
                ? new Outcome("This run has no ticket to update.")
                : throw new InvalidOperationException($"Step '{this.Id}' needs a run over a backlog; start it at the backlog of a project.");
        }

        switch (spec.Operation)
        {
            case SystemOperation.ApplyPlan:
                return new Outcome(await backlog.ApplyPlanAsync(this.Id, cancellationToken));

            case SystemOperation.StartWaves:
                var (text, stuck) = await backlog.RunWavesAsync(spec.Limit ?? SystemSpec.DefaultLimit, cancellationToken);
                return stuck is null ? new Outcome(text) : this.Failed(text, stuck);

            default:
                var (comment, parts) = dossier.TicketComment();
                return new Outcome(await backlog.UpdateTicketAsync(this.Id, spec.State, comment, cancellationToken), Posted: parts);
        }
    }

    /// <summary>
    /// Runs the commands of the step. What they write to $RESULTS_DIR is kept
    /// for a person and leaves the worktree, so it is never committed.
    /// </summary>
    private async Task<CommandResult> RunScriptAsync(RunWorktree worktree, string? address, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(worktree.Path, ".agentflow-results");
        var script = $$"""
            export RESULTS_DIR={{Quote(directory)}} PLAYWRIGHT_HTML_OPEN=never PLAYWRIGHT_HTML_OUTPUT_DIR={{Quote(directory + "/report")}}{{(address is null ? string.Empty : $" BASE_URL={Quote(address)}")}}
            mkdir -p "$RESULTS_DIR"; app=
            finish() { code=$?; [ -z "$app" ] || kill -- -$app 2>/dev/null; chmod -R g+rwX "$RESULTS_DIR" 2>/dev/null; exit $code; }
            trap finish EXIT

            """;
        if (spec.Start is not null)
        {
            script += $$"""
                if curl -s -o /dev/null --max-time 5 "$BASE_URL"; then
                  echo "Something else answers at $BASE_URL already, so these tests would not test this work."; exit 1
                fi
                setsid sh -c {{Quote(spec.Start)}} >"$RESULTS_DIR/application.log" 2>&1 &
                app=$!; waited=0
                until curl -s -o /dev/null --max-time 5 "$BASE_URL"; do
                  waited=$((waited+1))
                  if ! kill -0 $app 2>/dev/null || [ $waited -gt 180 ]; then
                    echo "The application does not answer at $BASE_URL:"; tail -n 50 "$RESULTS_DIR/application.log"; exit 1
                  fi
                  sleep 1
                done

                """;
        }

        // A shell of its own keeps a 'cd' of one command from moving the next.
        script += string.Join('\n', spec.Commands.Select(c => $"( {c}\n) || {{ code=$?; echo {Quote($"`{c}` ended with code")} $code >&2; exit $code; }}"));
        Remove(directory);
        try
        {
            return await agents.RunCommandsAsync(worktree with { Needs = flow.Needs }, [script], cancellationToken);
        }
        finally
        {
            dossier.Results?.Keep(dossier.RunId, this.Id, directory);
            Remove(directory);
        }
    }

    private static void Remove(string directory)
    {
        var found = new DirectoryInfo(directory);
        if (found.Exists)
        {
            found.Delete(recursive: found.LinkTarget is null);
        }
    }

    private static string Quote(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private async Task<Outcome> EndToEndAsync(RunWorktree worktree, string commit, CancellationToken cancellationToken)
    {
        if (spec.Stage is null)
        {
            var local = await this.RunScriptAsync(worktree, spec.Address, cancellationToken);
            return local.Passed
                ? new Outcome($"The end-to-end tests passed for {Short(commit)}.")
                : this.Failed($"The end-to-end tests failed for {Short(commit)}.", local.Output);
        }

        var (tools, stage, address) = await this.TestStageAsync(StageAction.EndToEndTest, commit, cancellationToken);
        var result = await this.RunScriptAsync(worktree, address, cancellationToken);
        await this.RecordAsync(tools, stage, StageAction.EndToEndTest, commit, result.Passed, result.Output, cancellationToken);
        return result.Passed
            ? new Outcome($"The end-to-end tests passed for {Short(commit)} on '{stage.Name}'.")
            : this.Failed($"The end-to-end tests failed for {Short(commit)} on '{stage.Name}'.", result.Output);
    }

    private async Task<Outcome> LoadTestAsync(string commit, CancellationToken cancellationToken)
    {
        var load = spec.Load ?? LoadSpec.Default;
        var (tools, stage, _) = await this.TestStageAsync(StageAction.LoadTest, commit, cancellationToken);
        var report = await tools.Access.LoadAsync(stage, load, cancellationToken);
        var passed = report.Requests > 0 && report.P95 <= load.P95Ms && report.ErrorPercent <= load.ErrorPercent;
        var summary = FormattableString.Invariant($"""
            {report.Requests} requests, {report.PerSecond} per second, {load.Users} at the same time, {load.Seconds} s
            95 of 100 within {report.P95} ms (limit {load.P95Ms} ms); half within {report.P50} ms, 99 of 100 within {report.P99} ms
            {report.ErrorPercent} % errors (limit {load.ErrorPercent} %)
            """) + string.Concat(report.Errors.Select(e => $"\n{e.Key}: {e.Value}"));
        dossier.Results?.Write(dossier.RunId, this.Id, new Dictionary<string, string>
        {
            ["load-test.txt"] = summary,
            ["load-test.json"] = JsonSerializer.Serialize(new { stage = stage.Name, commit, passed, limits = load, report }, Indented),
        });
        await this.RecordAsync(tools, stage, StageAction.LoadTest, commit, passed, summary, cancellationToken);
        return passed
            ? new Outcome($"The load test passed for {Short(commit)} on '{stage.Name}'.\n{summary}")
            : this.Failed($"The load test failed for {Short(commit)} on '{stage.Name}'.", summary);
    }

    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>A stage that may be tested and has the commit of this run.</summary>
    private async Task<(StageTools Tools, ProjectStage Stage, string Address)> TestStageAsync(StageAction action, string commit, CancellationToken cancellationToken)
    {
        var (tools, stage, all) = await this.StageAsync(cancellationToken);
        var records = await tools.Store.ListRecordsAsync(stage.ProjectId, cancellationToken);
        if (StageRules.WhyNot(stage, all, records, action, commit, dossier.Approval) is { } reason)
        {
            throw new InvalidOperationException($"Refused: {reason}");
        }

        if (StageRules.Current(stage, records) is { } current && current.Commit != commit)
        {
            throw new InvalidOperationException($"'{stage.Name}' has {Short(current.Commit)}, not {Short(commit)}; a test there would say nothing about this work.");
        }

        return (tools, stage, stage.Address ?? throw new InvalidOperationException($"'{stage.Name}' has no address to test."));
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

        // What the run did not change is at the host as it is.
        var branch = dossier.IsMerged || commit == worktree.BaseCommit ? worktree.BaseBranch : dossier.PullRequest is null ? null : worktree.Branch;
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

    private async Task<Outcome> AwaitReviewAsync(RunRepository repository, string commit, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (true)
        {
            var report = await pullRequests.ReviewAsync(repository, this.PullRequest, commit, cancellationToken);
            switch (report.State)
            {
                case ReviewState.Approved:
                    return new Outcome($"{string.Join(", ", report.People)} approved {Short(commit)}.");

                case ReviewState.Merged:
                    return new Outcome($"{this.PullRequest.Url} was merged by a person.", Merged: true);

                case ReviewState.Closed:
                    throw new InvalidOperationException($"{this.PullRequest.Url} was closed without a merge.");

                case ReviewState.ChangesRequested when report.Comments.Where(c => !dossier.Posted.Contains("review:" + c.Id)).ToList() is { Count: > 0 } open:
                    // Each comment goes back once; the next round waits for a new word.
                    var text = string.Join("\n\n", open.Select(c => $"- {c.Author}{(c.Place is null ? string.Empty : $", {c.Place}")}:\n  {Cut(c.Text).ReplaceLineEndings("\n  ")}"));
                    return this.Failed($"{string.Join(", ", report.People)} asked for changes of {Short(commit)}.", text.Length > 30_000 ? text[..30_000] + "…" : text)
                        with { Posted = [.. open.Select(c => "review:" + c.Id)] };
            }

            if (DateTimeOffset.UtcNow - started >= options.ReviewTimeout)
            {
                throw new InvalidOperationException($"Step '{this.Id}': nobody reviewed {this.PullRequest.Url} within {options.ReviewTimeout.TotalDays:0} days.");
            }

            await Task.Delay(options.ReviewInterval, cancellationToken);
        }

        static string Cut(string text) => text.Length > 4000 ? text[..4000] + "…" : text;
    }

    private async Task<CheckReport> AwaitChecksAsync(RunRepository repository, string commit, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (true)
        {
            var report = await pullRequests.ChecksAsync(repository, this.PullRequest, commit, cancellationToken);
            var waited = DateTimeOffset.UtcNow - started;
            if (report.State is CheckState.Passed or CheckState.Failed || (report.State == CheckState.None && (this.PullRequest.IsBranch || waited >= options.NoCheckGrace)))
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
