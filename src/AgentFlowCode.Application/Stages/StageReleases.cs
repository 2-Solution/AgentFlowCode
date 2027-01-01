namespace AgentFlowCode.Application.Stages;

using System.Collections.Concurrent;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

/// <summary>A run that has not ended and has a deployment to a stage before it.</summary>
/// <param name="IsDeploying">The deployment itself runs now.</param>
public sealed record ComingRelease(Guid StageId, Guid RunId, Guid TaskId, string Title, RunState State, bool IsDeploying);

/// <summary>Releases on the stages of a project: what is on its way, and one that a person starts (issue #81).</summary>
public sealed class StageReleases(
    IStageStore stages, IRunPersistence runs, IWorkflowStore workflows, IProjectStore projects, IOrchestrationService orchestration)
{
    private readonly WorkflowYamlParser parser = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> turns = new();

    public async Task<IReadOnlyList<ComingRelease>> ComingAsync(Guid projectId, IReadOnlyList<ProjectStage> all, CancellationToken cancellationToken)
    {
        var coming = new List<ComingRelease>();
        foreach (var run in all.Count == 0 ? [] : await runs.ListOpenProjectRunsAsync(projectId, cancellationToken))
        {
            foreach (var (node, name) in this.Deployments(run.Yaml))
            {
                var state = run.Steps.GetValueOrDefault(node, NodeRunState.Pending);
                if (state is not (NodeRunState.Completed or NodeRunState.Failed) && all.FirstOrDefault(s => IsNamed(s, name)) is { } stage)
                {
                    coming.Add(new ComingRelease(stage.Id, run.RunId, run.TaskId, run.Title, run.State, state == NodeRunState.Running));
                }
            }
        }

        return coming;
    }

    /// <summary>Starts a release as a run, so that it is seen, asked and kept like all other work. The rules of the stage hold.</summary>
    /// <param name="from">A branch, a commit, or null for the branch of the repository.</param>
    /// <exception cref="InvalidOperationException">It is not possible; the message says why.</exception>
    public async Task<TaskItem> StartAsync(Guid projectId, ProjectStage stage, string? from, string? by, CancellationToken cancellationToken)
    {
        if (stage.ReachedBy == StageReach.Address)
        {
            throw new InvalidOperationException($"'{stage.Name}' is only looked at; something else deploys there.");
        }

        from = string.IsNullOrWhiteSpace(from) ? null : from.Trim();
        if (from is not null && !GitAddress.IsBranch(from))
        {
            throw new InvalidOperationException("This is no name of a branch and no commit.");
        }

        if ((await projects.GetAsync(projectId, cancellationToken))?.Repositories.Any(r => !string.IsNullOrWhiteSpace(r.Location)) != true)
        {
            throw new InvalidOperationException("The project has no repository to release from.");
        }

        var turn = this.turns.GetOrAdd(stage.Id, _ => new SemaphoreSlim(1, 1)); // Two clicks at once start one release.
        await turn.WaitAsync(cancellationToken);
        try
        {
            var all = await stages.ListAsync(projectId, cancellationToken);
            if (GitAddress.IsCommit(from) && stage.NeedsPreviousStage && all.Where(s => s.Order < stage.Order).MaxBy(s => s.Order) is { } previous
                && !StageRules.HasPassed(previous, await stages.ListRecordsAsync(projectId, cancellationToken), from!))
            {
                throw new InvalidOperationException($"This commit has not passed '{previous.Name}' yet."); // Said now rather than in the run.
            }

            var workflow = await this.WorkflowAsync(projectId, stage, by, cancellationToken);
            if ((await runs.ListOpenProjectRunsAsync(projectId, cancellationToken)).Any(r => r.WorkflowId == workflow.Id))
            {
                throw new InvalidOperationException($"A release to '{stage.Name}' is at work already.");
            }

            var what = from is null ? string.Empty : GitAddress.IsCommit(from) ? $" {from[..7]}" : $" {from}";
            var task = new TaskItem
            {
                Title = $"Release{what} to {stage.Name}", Description = $"Brings{(what.Length == 0 ? " the current state" : what)} to the stage '{stage.Name}'.",
                ProjectId = projectId, WorkflowId = workflow.Id, BaseBranch = from,
            };
            await runs.AddTaskAsync(task, cancellationToken);
            await orchestration.StartRunAsync(task.Id, cancellationToken);
            await runs.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);
            return task;
        }
        finally
        {
            turn.Release();
        }
    }

    private async Task<WorkflowDefinition> WorkflowAsync(Guid projectId, ProjectStage stage, string? by, CancellationToken cancellationToken)
    {
        var (id, yaml) = (ReleaseWorkflow.IdOf(stage), ReleaseWorkflow.YamlOf(stage));
        var found = (await workflows.ListAsync(cancellationToken)).FirstOrDefault(w => w.ProjectId == projectId && w.WorkflowId == id);
        if (found is null)
        {
            found = new WorkflowDefinition
            {
                Name = $"Release to {stage.Name}", Title = $"Release to {stage.Name}", Description = "Runs when a person starts a release on the page of the stages.",
                ProjectId = projectId, WorkflowId = id, Yaml = yaml,
            };
            await workflows.AddAsync(found, by, cancellationToken);
        }
        else if (found.Yaml != yaml && ReleaseWorkflow.IsUntouched(stage, found.Yaml, this.Deployments(found.Yaml).Select(d => d.Stage).FirstOrDefault()))
        {
            (found.Yaml, found.Name, found.Title) = (yaml, $"Release to {stage.Name}", $"Release to {stage.Name}");
            await workflows.UpdateAsync(found, by, cancellationToken: cancellationToken);
        }

        return found;
    }

    private IEnumerable<(string Node, string Stage)> Deployments(string yaml)
    {
        try
        {
            return [.. this.parser.Parse(yaml).Actions.SelectMany(a => a.IsParallel ? a.Branches!.SelectMany(b => b) : [a])
                .Where(a => a.System is { Operation: SystemOperation.Deploy, Stage: not null }).Select(a => (a.Id, a.System!.Stage!))];
        }
        catch (WorkflowParseException)
        {
            return []; // A run from before a change of the format.
        }
    }

    private static bool IsNamed(ProjectStage stage, string name) => string.Equals(stage.Name, name, StringComparison.OrdinalIgnoreCase);
}
