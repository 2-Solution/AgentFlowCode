namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>The stage types of all projects and the stages that have them (ADR 0063). Everybody sees them, an administrator changes them.</summary>
[ApiController]
[Route("api/stage-types")]
[Produces("application/json")]
public sealed class StageTypesController(IStageTypeStore types, IStageStore stages, IProjectStore projects) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(StageTypesResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var all = await types.ListAsync(cancellationToken);
        var shown = new List<StageOfTypeDto>();
        foreach (var project in (await types.ListStagesAsync(cancellationToken)).GroupBy(s => s.ProjectId))
        {
            var records = await stages.ListRecordsAsync(project.Key, cancellationToken);
            shown.AddRange(project.Select(s => new StageOfTypeDto(s.ProjectId, s.Id, s.TypeId, s.Name, (s.HealthAddress ?? s.Address) is not null, StageRules.Current(s, records)?.Commit)));
        }

        return this.Ok(new StageTypesResponse(
            [.. all.Select(ToDto)],
            [.. (await projects.ListAsync(cancellationToken)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new PersonDto(p.Id, p.Name))],
            shown, this.User.IsInRole(SessionAuthenticationHandler.AdminRole)));
    }

    [HttpPost]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public Task<IActionResult> Add([FromBody] StageTypeDto request, CancellationToken cancellationToken) => this.SaveAsync(Guid.NewGuid(), true, request, cancellationToken);

    [HttpPut("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public Task<IActionResult> Update(Guid id, [FromBody] StageTypeDto request, CancellationToken cancellationToken) => this.SaveAsync(id, false, request, cancellationToken);

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var all = await types.ListAsync(cancellationToken);
        if (all.All(t => t.Id != id))
        {
            return this.NotFound();
        }

        var used = (await types.ListStagesAsync(cancellationToken)).Where(s => s.TypeId == id).Select(s => s.ProjectId).ToHashSet();
        if (used.Count > 0)
        {
            var names = (await projects.ListAsync(cancellationToken)).Where(p => used.Contains(p.Id)).Select(p => p.Name);
            return this.BadRequest(new ValidationProblemDto([$"Stages of these projects have this type: {string.Join(", ", names)}. Give them another one first."]));
        }

        if (all.Count == 1)
        {
            return this.BadRequest(new ValidationProblemDto(["One type has to stay."]));
        }

        await types.DeleteAsync(id, cancellationToken);
        return this.NoContent();
    }

    private async Task<IActionResult> SaveAsync(Guid id, bool isNew, StageTypeDto request, CancellationToken cancellationToken)
    {
        var all = await types.ListAsync(cancellationToken);
        if (!isNew && all.All(t => t.Id != id))
        {
            return this.NotFound();
        }

        var type = new StageType { Id = id, Name = request.Name?.Trim() ?? string.Empty, Order = request.Order, IsProduction = request.IsProduction };
        if (type.Name.Length is 0 or > 100)
        {
            return this.BadRequest(new ValidationProblemDto(["A stage type needs a name of at most 100 characters."]));
        }

        if (all.Any(t => t.Id != id && string.Equals(t.Name, type.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return this.BadRequest(new ValidationProblemDto([$"There is a stage type '{type.Name}' already."]));
        }

        await types.SaveAsync(type, cancellationToken);
        return this.Ok(ToDto(type));
    }

    private static StageTypeDto ToDto(StageType t) => new(t.Id, t.Name, t.Order, t.IsProduction);
}
