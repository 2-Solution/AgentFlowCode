namespace AgentFlowCode.Application.Hints;

using System.Globalization;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

/// <summary>A fact the system saw. Whether it matters, the AI judges by the rules of the person.</summary>
/// <param name="Key">The same as long as it is the same fact.</param>
/// <param name="Page">Where it is, as a path.</param>
/// <param name="CanBeRisk">Whether it may interrupt; the AI cannot make more of it.</param>
/// <param name="OnlyFacts">It is the result of a work: nothing but recording a fact may come of it.</param>
public sealed record Signal(string Key, string Text, string Page, bool CanBeRisk = false, bool ForAdministrators = false, bool OnlyFacts = false);

/// <summary>Collects facts, without a judgement and without an AI (ADR 0069).</summary>
public sealed class SignalFinder(
    IWorkflowStore workflows, IProjectStore projects, IStageStore stages, IConnectionStore connections, IRunnerStore runners, ICodingAgents agents,
    IDeviceStore devices, IRunPersistence runs, TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;

    private const int LongestResult = 600;
    private const int MostResults = 5;

    public async Task<IReadOnlyList<Signal>> FindAsync(bool isAdministrator, CancellationToken cancellationToken)
    {
        List<Signal> found = [];
        var allProjects = await projects.ListAsync(cancellationToken);
        var models = (await workflows.ListAsync(cancellationToken)).Select(w => (Workflow: w, Model: Read(w.Yaml))).Where(w => w.Model is not null).ToList();

        found.AddRange(models.Where(w => DeliversUntested(w.Model!)).Select(w => new Signal(
            $"untested:{w.Workflow.Id}", $"The workflow '{NameOf(w.Workflow)}' merges or deploys, but none of its steps runs checks or tests, or waits for those of the code host.",
            $"/workflows/{w.Workflow.Id}", CanBeRisk: true)));

        var used = models.SelectMany(w => w.Model!.Actions.SelectMany(a => a.Branches?.SelectMany(b => b).Prepend(a) ?? [a])
            .Where(a => a.Agent is { } agent && CodingHarness.IsKnown(agent.Harness)).Select(a => (Harness: a.Agent!.Harness.ToLowerInvariant(), Name: NameOf(w.Workflow)))).Distinct().ToLookup(x => x.Harness, x => x.Name);
        found.AddRange((await agents.SignInsAsync(cancellationToken)).Where(a => used.Contains(a.Harness) && (a.By is null || a.Problem is not null)).Select(a => new Signal(
            $"agent:{a.Harness}", $"The coding agent '{a.Harness}' cannot work yet ({a.Problem ?? "it is not signed in"}), but these workflows use it: {string.Join(", ", used[a.Harness].Take(5))}.", "/ai", ForAdministrators: true)));

        found.AddRange(allProjects.Where(p => p.DefaultWorkflowId is null).SelectMany(p => p.Backlogs.Where(b => b.DefaultWorkflowId is null && b.ProcessId is null && b.WorkflowMappings.Count == 0).Select(b => new Signal(
            $"no-workflow:{b.Id}", $"The backlog '{b.Name}' of the project '{p.Name}' has no workflow, so its tickets cannot start work.", $"/projects/{p.Id}/settings/backlogs"))));

        found.AddRange(await this.AwayAsync(allProjects, cancellationToken));
        found.AddRange(await this.ResultsAsync(cancellationToken));
        return [.. found.Where(s => isAdministrator || !s.ForAdministrators)];
    }

    /// <summary>It brings changes to others, and nobody tried them out by machine.</summary>
    public static bool DeliversUntested(WorkflowDefinitionModel model)
    {
        var operations = model.Actions.SelectMany(a => a.Branches?.SelectMany(b => b).Prepend(a) ?? [a]).Select(a => a.System?.Operation).OfType<string>().ToHashSet();
        return (operations.Contains(SystemOperation.MergePullRequest) || operations.Contains(SystemOperation.Deploy))
            && !operations.Overlaps([SystemOperation.Checks, SystemOperation.EndToEndTests, SystemOperation.AwaitChecks, SystemOperation.LoadTest, SystemOperation.Own]);
    }

    private async Task<IReadOnlyList<Signal>> AwayAsync(IReadOnlyList<Project> allProjects, CancellationToken cancellationToken)
    {
        List<Signal> found = [];
        var marks = await devices.ListMarksAsync(cancellationToken);
        void Look(string key, string name, string page, bool forAdministrators)
        {
            if (marks.GetValueOrDefault(key) is { MissingSince: { } since } mark && this.time.GetUtcNow() - since > TimeSpan.FromMinutes(10))
            {
                found.Add(new Signal(key, $"{name} does not answer since {At(since)}. Before, it answered on {mark.Days} different days.", page, ForAdministrators: forAdministrators));
            }
        }

        foreach (var project in allProjects)
        {
            foreach (var stage in await stages.ListAsync(project.Id, cancellationToken))
            {
                Look($"stage:{stage.Id}", $"The stage '{stage.Name}' of the project '{project.Name}'", $"/projects/{project.Id}/stages", false);
            }
        }

        foreach (var connection in await connections.ListAsync(cancellationToken))
        {
            Look($"connection:{connection.Id}", $"The connection '{connection.Name}'", "/resources", false);
        }

        foreach (var device in await devices.ListAsync(cancellationToken))
        {
            Look($"device:{device.Id}", $"The {device.Kind.ToString().ToLowerInvariant()} '{device.Name}'", "/resources", false);
        }

        found.AddRange((await runners.ListAsync(cancellationToken)).Where(r => !r.IsPaused && r.LastSeenAt is { } seen && this.time.GetUtcNow() - seen > TimeSpan.FromMinutes(10)).Select(r =>
            new Signal($"runner:{r.Id}", $"The runner '{r.Name}' was last connected {At(r.LastSeenAt!.Value)}.", "/resources", ForAdministrators: true)));
        return found;
    }

    /// <summary>What ended lately and has a result worth reading.</summary>
    private async Task<IEnumerable<Signal>> ResultsAsync(CancellationToken cancellationToken)
    {
        var ended = (await runs.ListRunsAsync(null, cancellationToken)).Where(r => r.State == RunState.Completed && r.CompletedAt > this.time.GetUtcNow().AddDays(-2)).OrderByDescending(r => r.CompletedAt).Take(MostResults);
        List<Signal> found = [];
        foreach (var run in ended)
        {
            if ((await runs.GetRunAsync(run.RunId, cancellationToken))?.FinalOutput is { Length: > 0 } result)
            {
                found.Add(new Signal($"result:{run.RunId}", $"The work '{run.Title}' of the project '{run.Project}' ({run.ProjectId}) ended with this result: {(result.Length > LongestResult ? result[..LongestResult] + " ..." : result)}",
                    $"/tasks/{run.TaskId}", OnlyFacts: true));
            }
        }

        return found;
    }

    private static string At(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string NameOf(WorkflowDefinition workflow) => workflow.Title ?? workflow.Name;

    private static WorkflowDefinitionModel? Read(string yaml)
    {
        try
        {
            return new WorkflowYamlParser().Parse(yaml);
        }
        catch (WorkflowParseException)
        {
            return null;
        }
    }
}
