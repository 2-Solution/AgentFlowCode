namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Application.WorkflowModeling;
using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Agent node executed by a coding agent in the git worktree of the run (ADR
/// 0034). Only the implementer may change files; its work is committed as a
/// checkpoint, so the reviewers read the real diff.
/// </summary>
internal sealed class CodingAgentExecutor(
    string id, string role, string harness, IReadOnlyList<string> tools, bool proposesChoices, bool reviews, RunDossier dossier, ICodingAgents agents, string? instructions = null)
    : Executor<FlowMessage, FlowMessage>(id)
{
    private bool MayWrite => tools.Contains(AgentTool.Write);

    private bool MayUseShell => tools.Contains(AgentTool.Shell);

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var repository = dossier.Repository
            ?? throw new InvalidOperationException($"Node '{this.Id}' needs a repository: add a local git repository to the project of the task.");
        var worktree = await agents.OpenWorktreeAsync(repository, cancellationToken);
        var before = await agents.ChangesAsync(worktree, cancellationToken);

        var prompt = this.Prompt(message, worktree, before);
        var answer = await dossier.RunStepAsync(this.Id, prompt, () => this.WorkAsync(worktree, prompt, cancellationToken));
        return await AgentAnswer.ReadAsync(this.Id, answer, message, proposesChoices, reviews, role, dossier, cancellationToken);
    }

    private async Task<string> WorkAsync(RunWorktree worktree, string prompt, CancellationToken cancellationToken)
    {
        var answer = await agents.RunAsync(new CodingStep(harness, worktree, prompt, this.MayWrite, this.MayUseShell), cancellationToken);
        if (this.MayWrite && (await agents.CheckpointAsync(worktree, $"Checkpoint of {this.Id}", cancellationToken)).Length == 0)
        {
            throw new InvalidOperationException($"Node '{this.Id}' finished without changing a file; there is nothing to review.");
        }

        return answer;
    }

    private string Prompt(FlowMessage message, RunWorktree worktree, string changes)
    {
        var parts = new List<string>
        {
            RoleInstructions.For(role, !proposesChoices && dossier.HasPlan, instructions),
            $"""
            You work without a person watching, in the git worktree {worktree.Path}
            (branch {worktree.Branch}). Stay inside it. {(this.MayWrite
                ? "Change files there. The system commits, pushes and opens pull requests; you must not."
                : "Read what you need, but change no file and make no commit.")}
            """,
        };
        if (changes.Length > 0)
        {
            parts.Add($"The work so far is the difference to {worktree.BaseCommit} (git diff {worktree.BaseCommit}):\n{changes}");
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
