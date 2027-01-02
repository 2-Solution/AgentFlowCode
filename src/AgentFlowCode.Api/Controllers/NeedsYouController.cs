namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Devices;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Distribution;
using Microsoft.AspNetCore.Mvc;

/// <summary>What does not go on without a person (issue #122). Every open page asks for it, so no other server is asked here.</summary>
[ApiController]
[Route("api/needs-you")]
[Produces("application/json")]
public sealed class NeedsYouController(
    IRunPersistence runs, IProjectStore projects, IStageTypeStore stages, IConnectionStore connections, IRunnerStore runners, IDeviceStore marks, Distributor distributor) : ControllerBase
{
    private const int Days = 14;

    [HttpGet]
    [ProducesResponseType(typeof(NeedsYouDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var first = DateTimeOffset.Now.AddDays(-Days);
        var waiting = (await runs.ListRunsAsync(null, cancellationToken)).Where(r => r.Number == r.Of
            && (r.State is RunState.WaitingForUser or RunState.Paused || (r.State == RunState.Failed && (r.CompletedAt ?? r.StartedAt) >= first))).ToList();
        var progress = await runs.ListRunProgressAsync([.. waiting.Select(r => r.RunId)], cancellationToken);
        var found = waiting
            .Select(r => new DashboardRunDto(r.RunId, r.TaskId, r.Title, r.Project, RunMapper.ToDto(progress.GetValueOrDefault(r.RunId)) ?? new TaskRunDto(r.State.ToString(), null, r.StartedAt)))
            .ToLookup(r => r.Run.State == nameof(RunState.Failed));
        return this.Ok(new NeedsYouDto(
            [.. found[false].OrderBy(r => r.Run.Since), .. found[true].OrderByDescending(r => r.Run.Since)], await this.BrokenAsync(cancellationToken)));
    }

    private async Task<IReadOnlyList<BrokenDto>> BrokenAsync(CancellationToken cancellationToken)
    {
        var missing = (await marks.ListMarksAsync(cancellationToken)).Values.Where(m => m.MissingSince is not null).ToDictionary(m => m.Key, m => m.MissingSince);
        var work = distributor.Work.Where(w => w.Waits is not null).ToList();
        var broken = new List<BrokenDto>();
        if (missing.Count > 0)
        {
            var names = (await projects.ListAsync(cancellationToken)).ToDictionary(p => p.Id, p => p.Name);
            broken.AddRange((await stages.ListStagesAsync(cancellationToken)).Where(s => missing.ContainsKey($"stage:{s.Id}"))
                .Select(s => new BrokenDto("stage", s.Id, s.Name, s.ProjectId, names.GetValueOrDefault(s.ProjectId), missing[$"stage:{s.Id}"])));
            broken.AddRange((await connections.ListAsync(cancellationToken)).Where(c => missing.ContainsKey($"connection:{c.Id}"))
                .Select(c => new BrokenDto("connection", c.Id, c.Name, null, null, missing[$"connection:{c.Id}"])));
        }

        if (work.Count > 0)
        {
            broken.AddRange((await runners.ListAsync(cancellationToken)).Where(r => !r.IsPaused && !distributor.StateOf(r.Id).IsConnected && distributor.IsMissed(Distributor.Labels(r)))
                .Select(r => new BrokenDto("runner", r.Id, r.Name, null, null, r.LastSeenAt)));
        }

        return [.. broken.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}
