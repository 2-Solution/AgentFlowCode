namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Agent node executed by a coding agent in the git worktree of the run (ADR
/// 0034). Only the implementer may change files; its work is committed as a
/// checkpoint, so the reviewers read the real diff.
/// </summary>
internal sealed class CodingAgentExecutor(
    string id, string role, string harness, bool proposesChoices, bool reviews, RunDossier dossier, ICodingAgents agents)
    : Executor<FlowMessage, FlowMessage>(id)
{
    private bool MayWrite => string.Equals(role, "implementer", StringComparison.OrdinalIgnoreCase);

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var repository = dossier.Repository
            ?? throw new InvalidOperationException($"Node '{this.Id}' needs a repository: add a local git repository to the project of the task.");
        var worktree = await agents.OpenWorktreeAsync(repository, cancellationToken);
        var before = await agents.ChangesAsync(worktree, cancellationToken);

        var answer = await agents.RunAsync(
            new CodingStep(harness, worktree, this.Prompt(message, worktree, before), this.MayWrite), cancellationToken);

        if (this.MayWrite)
        {
            var changes = await agents.CheckpointAsync(worktree, $"Checkpoint of {this.Id}", cancellationToken);
            if (changes.Length == 0)
            {
                throw new InvalidOperationException($"Node '{this.Id}' finished without changing a file; there is nothing to review.");
            }
        }

        return AgentAnswer.Read(this.Id, answer, message, proposesChoices, reviews, role, dossier);
    }

    private string Prompt(FlowMessage message, RunWorktree worktree, string changes)
    {
        var parts = new List<string>
        {
            RoleInstructions.For(role, !proposesChoices && dossier.HasPlan),
            $"""
            You work without a person watching, in the git worktree {worktree.Path}
            (branch {worktree.Branch}). Stay inside it. {(this.MayWrite
                ? "Change files there and run the tests. Do not push, and do not change branches."
                : "Read and run what you need, but change no file and make no commit.")}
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
