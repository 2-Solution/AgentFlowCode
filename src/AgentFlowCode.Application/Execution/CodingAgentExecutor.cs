namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Application.WorkflowModeling;
using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Agent node executed by a coding agent in the git worktree of the run (ADR
/// 0034). Only the implementer may change files; its work is committed as a
/// checkpoint, so the reviewers read the real diff.
/// </summary>
internal sealed class CodingAgentExecutor(
    string id, string role, string harness, IReadOnlyList<string> tools, bool proposesChoices, bool reviews, RunDossier dossier, ICodingAgents agents, string? instructions = null, int parallel = 1, IReadOnlyList<string>? needs = null)
    : Executor<FlowMessage, FlowMessage>(id)
{
    private bool MayWrite => tools.Contains(AgentTool.Write);

    private bool MayUseShell => tools.Contains(AgentTool.Shell);

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var repository = dossier.Repository
            ?? throw new InvalidOperationException($"Node '{this.Id}' needs a repository: add a repository to the project of the task.");
        var worktree = await agents.OpenWorktreeAsync(repository, cancellationToken);
        var before = await agents.ChangesAsync(worktree, cancellationToken);

        var prompt = this.Prompt(message, worktree, worktree.BaseCommit, before);
        if (parallel > 1 && this.MayWrite && !message.IsFollowUp && dossier.Packages.Count > 1)
        {
            var all = await dossier.RunStepAsync(this.Id, prompt, () => this.WorkInPackagesAsync(message, worktree, cancellationToken));
            dossier.NoteChange();
            return await AgentAnswer.ReadAsync(this.Id, all, message, proposesChoices, reviews, role, dossier, cancellationToken);
        }

        var answer = await dossier.RunStepAsync(this.Id, prompt, () => this.WorkAsync(worktree, prompt, cancellationToken));
        if (this.MayWrite)
        {
            dossier.NoteChange();
        }

        // Also a reviewer whose findings no step collects.
        if (reviews || (!this.MayWrite && role.Contains("review", StringComparison.OrdinalIgnoreCase)))
        {
            dossier.NoteReview();
        }

        return await AgentAnswer.ReadAsync(this.Id, answer, message, proposesChoices, reviews, role, dossier, cancellationToken);
    }

    private async Task<string> WorkAsync(RunWorktree worktree, string prompt, CancellationToken cancellationToken)
    {
        await using var extra = await StepToolbox.OpenAsync(this.Id, tools, dossier, cancellationToken);
        var answer = await agents.RunAsync(new CodingStep(harness, worktree with { Needs = needs ?? [] }, prompt, this.MayWrite, this.MayUseShell) { Tools = extra }, cancellationToken);
        if (this.MayWrite && (await agents.CheckpointAsync(worktree, $"Checkpoint of {this.Id}", cancellationToken)).Length == 0)
        {
            throw new InvalidOperationException($"Node '{this.Id}' finished without changing a file; there is nothing to review.");
        }

        return answer;
    }

    /// <summary>
    /// One implementer per package, each in a worktree of its own (ADR 0048).
    /// What collides when it is put together is done again on top of the rest.
    /// </summary>
    private async Task<string> WorkInPackagesAsync(FlowMessage message, RunWorktree worktree, CancellationToken cancellationToken)
    {
        await using var extra = await StepToolbox.OpenAsync(this.Id, tools, dossier, cancellationToken);
        var packages = dossier.Packages;
        var answers = new Dictionary<WorkPackage, string>();
        using var places = new SemaphoreSlim(parallel);
        foreach (var group in WorkPackages.Groups(packages))
        {
            var changes = await agents.ChangesAsync(worktree, cancellationToken);
            Task<string> DoAsync(RunWorktree place, WorkPackage package, string? note = null) => agents.RunAsync(
                new CodingStep(harness, place with { Needs = needs ?? [] }, $"{this.Prompt(message, place, worktree.BaseCommit, changes)}\n\n{Describe(package, packages, note)}", this.MayWrite, this.MayUseShell) { Tools = extra }, cancellationToken);

            if (group.Count == 1)
            {
                answers[group[0]] = await DoAsync(worktree, group[0]);
                await agents.CheckpointAsync(worktree, group[0].Title, cancellationToken);
                continue;
            }

            var trees = new List<RunWorktree>();
            try
            {
                foreach (var package in group)
                {
                    trees.Add(await agents.OpenPackageAsync(worktree, packages.ToList().IndexOf(package) + 1, cancellationToken));
                }

                var done = await Task.WhenAll(group.Select(async (package, i) =>
                {
                    await places.WaitAsync(cancellationToken);
                    try
                    {
                        var answer = await DoAsync(trees[i], package);
                        await agents.CheckpointAsync(trees[i], package.Title, cancellationToken);
                        return answer;
                    }
                    finally
                    {
                        places.Release();
                    }
                }));

                for (var i = 0; i < group.Count; i++)
                {
                    answers[group[i]] = done[i];
                    if (!await agents.TakeOverAsync(worktree, trees[i], group[i].Title, cancellationToken))
                    {
                        changes = await agents.ChangesAsync(worktree, cancellationToken);
                        answers[group[i]] = await DoAsync(
                            worktree, group[i], "A first attempt collided with the packages that are in this worktree now. Do the package again, on top of them, and keep their work.");
                        await agents.CheckpointAsync(worktree, group[i].Title, cancellationToken);
                    }
                }
            }
            finally
            {
                foreach (var tree in trees)
                {
                    await agents.RemovePackageAsync(worktree, tree, CancellationToken.None);
                }
            }
        }

        if ((await agents.ChangesAsync(worktree, cancellationToken)).Length == 0)
        {
            throw new InvalidOperationException($"Node '{this.Id}' finished without changing a file; there is nothing to review.");
        }

        var parts = packages.Select(p => (p.Title, Answer: Handoff.Extract(answers[p]))).ToList();
        return $"""
            {string.Join("\n\n", parts.Select(p => $"## {p.Title}\n\n{p.Answer.Content}"))}

            ```handoff
            {string.Join('\n', parts.Select(p => $"[{p.Title}]\n{(p.Answer.Summary.Length > 800 ? p.Answer.Summary[..800] + "…" : p.Answer.Summary).Replace("```", "~~~", StringComparison.Ordinal)}"))}
            ```
            """;
    }

    private static string Describe(WorkPackage package, IReadOnlyList<WorkPackage> all, string? note) => $"""
        # Your work package

        {package.Title}: {package.Task}

        Do only this package. Other implementers do the others: {string.Join("; ", all.Where(p => p != package).Select(p => p.Title))}.
        {note}
        """.TrimEnd();

    private string Prompt(FlowMessage message, RunWorktree worktree, string baseCommit, string changes)
    {
        var parts = new List<string>
        {
            RoleInstructions.For(role, !proposesChoices && dossier.HasPlan, instructions, dossier.SplitsWork),
            $"""
            You work without a person watching, in the git worktree {worktree.Path}
            (branch {worktree.Branch}). Stay inside it. {(this.MayWrite
                ? "Change files there. The system commits, pushes and opens pull requests; you must not."
                : "Read what you need, but change no file and make no commit.")}
            """,
        };
        if (changes.Length > 0)
        {
            parts.Add($"The work so far is the difference to {baseCommit} (git diff {baseCommit}):\n{changes}");
        }

        if (StepToolbox.Describe(tools, dossier) is { } about)
        {
            parts.Add(about);
        }

        if (!this.MayWrite && dossier.PullRequest is { } pull)
        {
            parts.Add($"It is offered as {(pull.IsBranch ? "the branch" : $"the pull request {pull.Url}, from")} {worktree.Branch}, to be merged into {worktree.BaseBranch}. Judge exactly this difference, and whether it does what the task asks for.");
        }

        if (proposesChoices && message.MayAsk)
        {
            parts.Add(AgentQuestionProposal.Instruction);
        }

        if (reviews)
        {
            parts.Add(ReviewVerdict.Instruction);
        }

        parts.Add(Handoff.Instruction);
        parts.Add(dossier.BriefFor(this.Id, message));
        return string.Join("\n\n", parts);
    }
}
