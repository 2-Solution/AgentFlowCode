namespace AgentFlowCode.Application.Stages;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;

public interface IStageStore
{
    /// <summary>The stages of a project on their way to production.</summary>
    Task<IReadOnlyList<ProjectStage>> ListAsync(Guid projectId, CancellationToken cancellationToken = default);

    Task AddAsync(ProjectStage stage, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(ProjectStage stage, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid projectId, Guid stageId, CancellationToken cancellationToken = default);

    Task AddRecordAsync(StageRecord entry, CancellationToken cancellationToken = default);

    /// <summary>What ran on the stages of a project, newest first.</summary>
    Task<IReadOnlyList<StageRecord>> ListRecordsAsync(Guid projectId, CancellationToken cancellationToken = default);
}

/// <summary>A deployment or a way back.</summary>
/// <param name="Commit">What has to run afterwards.</param>
/// <param name="Branch">Branch at the code host that has the commit; null while nothing is pushed.</param>
public sealed record StageChange(StageAction Action, string Commit, string? Branch, RunRepository Repository, RunWorktree Worktree);

/// <param name="Version">The commit that runs; null when the stage does not tell.</param>
public sealed record StageStatus(bool? IsHealthy, string? Version, string Details);

/// <summary>What a load test measured; times in milliseconds.</summary>
public sealed record LoadReport(
    int Requests, double PerSecond, double P50, double P95, double P99, double ErrorPercent, IReadOnlyDictionary<string, int> Errors);

/// <summary>Reaches the stages. Credentials stay behind this interface.</summary>
public interface IStageAccess
{
    Task<CommandResult> ChangeAsync(ProjectStage stage, StageChange change, CancellationToken cancellationToken);

    Task<StageStatus> LookAsync(ProjectStage stage, CancellationToken cancellationToken);

    /// <summary>Puts load on the address of the stage. The rules were checked before.</summary>
    Task<LoadReport> LoadAsync(ProjectStage stage, WorkflowModeling.LoadSpec load, CancellationToken cancellationToken);
}

/// <summary>What a run needs for its steps on stages.</summary>
public sealed record StageTools(IStageStore Store, IStageAccess Access);

/// <summary>Who approved the work as it stands now; a later change of the code takes it back.</summary>
public sealed record StageApproval(Guid UserId, string Name);

/// <summary>
/// The rules of the stages, all in one place (ADR 0043). They hold whatever a
/// workflow says.
/// </summary>
public static class StageRules
{
    /// <param name="records">Of the whole project, newest first.</param>
    /// <returns>Null when it is allowed, otherwise why not.</returns>
    public static string? WhyNot(
        ProjectStage stage, IReadOnlyList<ProjectStage> stages, IReadOnlyList<StageRecord> records, StageAction action, string commit, StageApproval? approval)
    {
        if (action is StageAction.EndToEndTest or StageAction.LoadTest)
        {
            return stage.Kind == StageKind.Production
                ? $"'{stage.Name}' is production; {(action == StageAction.LoadTest ? "load" : "end-to-end")} tests never run there."
                : null;
        }

        if (action != StageAction.Deploy)
        {
            return null;
        }

        if (stage.NeedsApproval && approval is null)
        {
            return $"a deployment to '{stage.Name}' needs the approval of a person after the last change; put an approval before it.";
        }

        if (stage.NeedsApproval && stage.ApproverIds.Count > 0 && !stage.ApproverIds.Contains(approval!.UserId))
        {
            return $"{approval.Name} may not approve deployments to '{stage.Name}'.";
        }

        if (stage.NeedsPreviousStage)
        {
            var previous = stages.Where(s => s.Order < stage.Order).MaxBy(s => s.Order);
            if (previous is not null && !HasPassed(previous, records, commit))
            {
                return $"this commit has not passed '{previous.Name}' yet.";
            }
        }

        return null;
    }

    /// <summary>The commit was deployed there, was looked at, and nothing that was looked at failed in the end.</summary>
    public static bool HasPassed(ProjectStage stage, IReadOnlyList<StageRecord> records, string commit)
    {
        var own = records.Where(r => r.StageId == stage.Id).OrderBy(r => r.At).ToList();
        var deployed = own.FindLastIndex(r => r.Action is StageAction.Deploy or StageAction.Rollback && r.Commit == commit);
        if (deployed < 0 || !own[deployed].Succeeded)
        {
            // Something else deploys to a stage that is only an address.
            if (deployed >= 0 || stage.ReachedBy != StageReach.Address)
            {
                return false;
            }
        }

        var looked = own.Skip(deployed + 1)
            .TakeWhile(r => r.Action is not (StageAction.Deploy or StageAction.Rollback))
            .Where(r => r.Commit == commit)
            .GroupBy(r => r.Action).Select(g => g.Last()).ToList();
        return looked.Count > 0 && looked.All(r => r.Succeeded);
    }

    /// <summary>What was deployed last; null when nothing was.</summary>
    public static StageRecord? Current(ProjectStage stage, IReadOnlyList<StageRecord> records) =>
        records.Where(r => r.StageId == stage.Id && r.Succeeded && r.Action is StageAction.Deploy or StageAction.Rollback && r.StageId == stage.Id).MaxBy(r => r.At);

    /// <summary>The last commit that passed the stage, other than the given one.</summary>
    public static string? LastGood(ProjectStage stage, IReadOnlyList<StageRecord> records, string notThis) =>
        records.Where(r => r.StageId == stage.Id && r.Commit != notThis).OrderByDescending(r => r.At)
            .Select(r => r.Commit).Distinct().FirstOrDefault(c => HasPassed(stage, records, c));

    /// <summary>True when what runs is the commit, however many characters of it the stage shows.</summary>
    public static bool IsVersion(string? version, string commit) =>
        version is null || (version.Length >= 7 && commit.StartsWith(version, StringComparison.OrdinalIgnoreCase))
        || (commit.Length >= 7 && version.Contains(commit[..7], StringComparison.OrdinalIgnoreCase));
}
