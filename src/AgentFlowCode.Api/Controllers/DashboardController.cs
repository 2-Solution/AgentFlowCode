namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Distribution;
using Microsoft.AspNetCore.Mvc;

/// <summary>What matters now (issue #87). Only from what is kept here: no other server is asked.</summary>
[ApiController]
[Route("api/dashboard")]
[Produces("application/json")]
public sealed class DashboardController(IRunPersistence runs, IProjectStore projects, IBacklogItemStore items, IStageStore stages, IRunnerStore runners, Distributor distributor) : ControllerBase
{
    private const int Days = 14;

    [HttpGet]
    [ProducesResponseType(typeof(DashboardDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] Guid? projectId, CancellationToken cancellationToken)
    {
        var all = await runs.ListRunsAsync(projectId, cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = today.AddDays(1 - Days);
        static DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(at.LocalDateTime);
        var latest = all.Where(r => r.Number == r.Of).ToList();
        var needsYou = latest.Where(r => r.State == RunState.WaitingForUser || (r.State == RunState.Failed && DayOf(r.CompletedAt ?? r.StartedAt) >= first)).ToList();
        var running = all.Where(r => r.State is RunState.Running or RunState.Pending or RunState.Paused).ToList();
        var done = latest.Where(r => r.State == RunState.Completed).OrderByDescending(r => r.CompletedAt).Take(5).ToList();
        var progress = await runs.ListRunProgressAsync([.. needsYou.Concat(running).Concat(done).Select(r => r.RunId)], cancellationToken);
        DashboardRunDto ToDto(RunListEntry r) => new(
            r.RunId, r.TaskId, r.Title, r.Project, RunMapper.ToDto(progress.GetValueOrDefault(r.RunId)) ?? new TaskRunDto(r.State.ToString(), null, r.StartedAt));

        var ended = all.Where(r => r.State is RunState.Completed or RunState.Failed).ToLookup(r => DayOf(r.CompletedAt ?? r.StartedAt));
        var counts = await items.CountAsync(cancellationToken);
        var shown = new List<DashboardProjectDto>();
        foreach (var project in (await projects.ListAsync(cancellationToken)).Where(p => projectId is null || p.Id == projectId).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            int Of(params BacklogItemState[] states) => project.Backlogs.Sum(b => states.Sum(s => counts.GetValueOrDefault((b.Id, s))));
            var own = await stages.ListAsync(project.Id, cancellationToken);
            var records = own.Count == 0 ? [] : await stages.ListRecordsAsync(project.Id, cancellationToken);
            shown.Add(new DashboardProjectDto(
                project.Id, project.Name, Of(BacklogItemState.Open), Of(BacklogItemState.InProgress), Of(BacklogItemState.Done, BacklogItemState.Closed),
                running.Count(r => r.ProjectId == project.Id), needsYou.Count(r => r.ProjectId == project.Id),
                [.. own.Select(s => StageRules.Current(s, records) is var c ? new DashboardStageDto(s.Id, s.Name, (s.HealthAddress ?? s.Address) is not null, c?.Commit, c?.TaskTitle, c?.At) : null!)]));
        }

        return this.Ok(new DashboardDto(
            [.. needsYou.OrderByDescending(r => r.State == RunState.WaitingForUser).Select(ToDto)], [.. running.Select(ToDto)], [.. done.Select(ToDto)],
            [.. Enumerable.Range(0, Days).Select(n => first.AddDays(n)).Select(d => new DashboardDayDto(
                d, ended[d].Count(r => r.State == RunState.Completed), ended[d].Count(r => r.State == RunState.Failed)))],
            shown)
        {
            Runners = await this.RunnersAsync(running, ToDto, cancellationToken),
            Waiting = [.. WorkOf(distributor.Work.Where(w => w.Waits is not null), running, ToDto)],
        });
    }

    private static IEnumerable<DashboardWorkDto> WorkOf(IEnumerable<StepAtWork> steps, List<RunListEntry> running, Func<RunListEntry, DashboardRunDto> toDto) =>
        from step in steps
        let run = running.FirstOrDefault(r => r.RunId.ToString("N").StartsWith(step.Run, StringComparison.Ordinal))
        where run is not null
        select new DashboardWorkDto(toDto(run), run.Workflow, step.Since, step.Waits);

    private async Task<IReadOnlyList<DashboardRunnerDto>> RunnersAsync(List<RunListEntry> running, Func<RunListEntry, DashboardRunDto> toDto, CancellationToken cancellationToken)
    {
        var work = distributor.Work;
        DashboardRunnerDto Of(Guid? id, string name, IReadOnlyList<string> labels, string state, DateTimeOffset? since)
        {
            var steps = work.Where(w => w.Waits is null && w.Runner == (id ?? Guid.Empty)).ToList();
            var own = WorkOf(steps, running, toDto).ToList();
            return new DashboardRunnerDto(
                id, name, labels, state, since, own, steps.Count - own.Count,
                state == "Gone" && work.Any(w => w.Runner is null && w.Needs.All(n => labels.Contains(n, StringComparer.OrdinalIgnoreCase))));
        }

        return
        [
            .. distributor.HasBuiltIn ? [Of(null, "Built-in runner", ["linux"], distributor.WhyNotBuiltIn is null ? "Ready" : "Off", distributor.FreeSince(Guid.Empty))] : Array.Empty<DashboardRunnerDto>(),
            .. (await runners.ListAsync(cancellationToken)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => distributor.StateOf(r.Id).IsConnected || r.IsPaused
                ? Of(r.Id, r.Name, [.. Distributor.Labels(r)], r.IsPaused ? "Paused" : "Ready", distributor.FreeSince(r.Id))
                : Of(r.Id, r.Name, [.. Distributor.Labels(r)], "Gone", r.LastSeenAt)),
        ];
    }
}
