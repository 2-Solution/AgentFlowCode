namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Execution;
using Microsoft.AspNetCore.Mvc;

/// <summary>Every run there was, a part at a time (issue #77, #78).</summary>
[ApiController]
[Route("api/runs")]
[Produces("application/json")]
public sealed class RunsController(IRunPersistence runs, IToolUseStore toolUses) : ControllerBase
{
    private const int Most = 500;

    /// <param name="take">How many of the found ones; the answer says how many there are.</param>
    [HttpGet]
    [ProducesResponseType(typeof(RunListDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] Guid? projectId, [FromQuery] string? search, [FromQuery] string? state, [FromQuery] string? project, [FromQuery] string? workflow,
        [FromQuery] string? sort, [FromQuery] bool descending = true, [FromQuery] int skip = 0, [FromQuery] int take = 50, CancellationToken cancellationToken = default)
    {
        var all = await runs.ListRunsAsync(projectId, cancellationToken);
        var found = new RunListView(search, state, project, workflow, sort ?? "started", descending).Apply(all);
        var page = found.Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, Most)).ToList();
        var progress = await runs.ListRunProgressAsync([.. page.Select(r => r.RunId)], cancellationToken);
        return this.Ok(new RunListDto(
            [.. page.Select(r => new RunListItemDto(
                r.RunId, r.TaskId, r.Title, r.Item, r.Project, r.Workflow, r.StartedAt, r.CompletedAt, r.Number, r.Of,
                RunMapper.ToDto(progress.GetValueOrDefault(r.RunId)) ?? new TaskRunDto(r.State.ToString(), null, r.StartedAt)))],
            found.Count, all.Count, all.GroupBy(r => r.State.ToString()).ToDictionary(g => g.Key, g => g.Count()), Names(all.Select(r => r.Project)), Names(all.Select(r => r.Workflow))));
    }

    /// <summary>Which tools its agents used, never what was said.</summary>
    [HttpGet("{runId:guid}/tools")]
    public async Task<IReadOnlyList<ToolUseDto>> Tools(Guid runId, CancellationToken cancellationToken) =>
        [.. (await toolUses.ListAsync(runId, cancellationToken)).Select(u => new ToolUseDto(u.NodeId, u.Tool, u.About, u.At, u.Problem))];

    private static List<string> Names(IEnumerable<string?> names) => [.. names.OfType<string>().Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
}
