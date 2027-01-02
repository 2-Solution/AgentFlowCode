namespace AgentFlowCode.Application.Stages;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Processes;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;

/// <summary>The rules for work on code; the process itself knows nothing of it (ADR 0068).</summary>
public sealed class CodeRules(IRunPersistence runs, IProjectStore projects, IStageStore stages, PullRequestDesk pullRequests) : IProcessRuleSource
{
    public IEnumerable<ProcessRule> Rules =>
    [
        new("merged", "Its pull request is merged", null, this.WhyNotMergedAsync),
        new("released", "It runs on a stage", "stage", this.WhyNotReleasedAsync),
    ];

    private async Task<string?> WhyNotMergedAsync(RuleCase about, CancellationToken cancellationToken)
    {
        if (about.Run is null || await runs.GetTaskAsync(about.Run.TaskId, cancellationToken) is not { ProjectId: { } id } || await projects.GetAsync(id, cancellationToken) is not { } project)
        {
            return "There is no pull request of it.";
        }

        var branch = RepositoryBranch.Of(about.Run.Id);
        string? problem = null;
        foreach (var repository in project.Repositories.Where(r => !string.IsNullOrWhiteSpace(r.Location)))
        {
            var page = await pullRequests.ReadAsync(repository, cancellationToken);
            problem ??= page.Problem;
            if (page.PullRequests.FirstOrDefault(p => p.Info.From == branch) is { } found)
            {
                return found.Info.State switch
                {
                    PullRequestState.Merged => null,
                    PullRequestState.Open => $"The pull request #{found.Info.Id} is still open.",
                    _ => $"The pull request #{found.Info.Id} was closed without a merge.",
                };
            }
        }

        return problem is null ? "There is no pull request of it." : $"The pull requests cannot be read: {problem}";
    }

    private async Task<string?> WhyNotReleasedAsync(RuleCase about, CancellationToken cancellationToken)
    {
        if (about.Run is null || await runs.GetTaskAsync(about.Run.TaskId, cancellationToken) is not { ProjectId: { } id } task)
        {
            return $"It is not on '{about.Value}' yet.";
        }

        if ((await stages.ListAsync(id, cancellationToken)).FirstOrDefault(s => s.Name.Equals(about.Value, StringComparison.OrdinalIgnoreCase)) is not { } stage)
        {
            return $"The project has no stage '{about.Value}'.";
        }

        return (await stages.ListRecordsAsync(id, cancellationToken)).Any(r => r.StageId == stage.Id && r.TaskId == task.Id && r is { Action: StageAction.Deploy, Succeeded: true })
            ? null : $"It is not on '{stage.Name}' yet.";
    }
}
