namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Processes;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;

/// <summary>Processes, and the way of the tickets through them (ADR 0068).</summary>
[ApiController]
[Route("api")]
[Produces("application/json")]
public sealed class ProcessesController(
    IProcessStore store, IProjectStore projects, IBacklogItemStore items, ProcessDesk desk, ProcessRules rules, ILogger<ProcessesController> logger) : ControllerBase
{
    private string UserName => this.User.Identity?.Name ?? "unknown";

    [HttpGet("processes")]
    public async Task<ProcessesResponse> List(CancellationToken cancellationToken)
    {
        var uses = await this.UsesAsync(cancellationToken);
        return new([.. (await store.ListAsync(cancellationToken)).Select(p => ToDto(p, uses))], ProcessTemplates.All, [.. rules.All.Select(r => new ProcessRuleDto(r.Key, r.Title, r.Takes))]);
    }

    [HttpPost("processes")]
    public Task<IActionResult> Add([FromBody] SaveProcessRequest request, CancellationToken cancellationToken) => this.SaveAsync(new ProcessRecord { Revision = 0 }, request, cancellationToken);

    [HttpPut("processes/{id:guid}")]
    public async Task<IActionResult> Save(Guid id, [FromBody] SaveProcessRequest request, CancellationToken cancellationToken) =>
        await store.GetAsync(id, cancellationToken) is { } process ? await this.SaveAsync(process, request, cancellationToken) : this.NotFound();

    [HttpDelete("processes/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is null)
        {
            return this.NotFound();
        }

        if (await store.DeleteAsync(id, cancellationToken))
        {
            return this.NoContent();
        }

        var uses = string.Join(", ", (await this.UsesAsync(cancellationToken)).Where(u => u.Process == id).Select(u => u.Use.Project + " / " + u.Use.Backlog));
        return this.Conflict(new ValidationProblemDto([$"These backlogs use it: {uses}."]));
    }

    /// <summary>Where a ticket can go now, and what is missing.</summary>
    [HttpGet("projects/{projectId:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}/moves")]
    public async Task<IActionResult> Moves(Guid projectId, Guid backlogId, Guid itemId, CancellationToken cancellationToken)
    {
        if (await projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is not { } backlog || await desk.OfAsync(backlog, cancellationToken) is not { } process)
        {
            return this.NotFound();
        }

        var all = await items.ListAsync(backlogId, cancellationToken);
        return all.FirstOrDefault(i => i.Id == itemId) is not { } item ? this.NotFound()
            : this.Ok((await desk.PossibleAsync(process, all, item, this.UserName, cancellationToken)).Select(m => new PossibleMoveDto(m.To.Id, m.To.Title, m.Missing)));
    }

    /// <summary>A person moves a ticket; that is also how a person agrees.</summary>
    [HttpPost("projects/{projectId:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}/moves")]
    public async Task<IActionResult> Move(Guid projectId, Guid backlogId, Guid itemId, [FromBody] MoveItemRequest request, CancellationToken cancellationToken)
    {
        if (await projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is not { } backlog)
        {
            return this.NotFound();
        }

        var missing = await desk.MoveAsync(projectId, backlog, itemId, request.To ?? string.Empty, this.UserName, cancellationToken);
        return missing.Count > 0 ? this.Conflict(new ValidationProblemDto(missing)) : this.Ok(CatalogMapper.ToDto((await items.GetAsync(itemId, cancellationToken))!));
    }

    private async Task<IActionResult> SaveAsync(ProcessRecord process, SaveProcessRequest request, CancellationToken cancellationToken)
    {
        ProcessDefinition definition;
        try
        {
            definition = ProcessDefinition.Parse(request.Yaml ?? string.Empty, rules.WhyNoRule);
        }
        catch (WorkflowParseException e)
        {
            return this.BadRequest(new ValidationProblemDto(e.Errors));
        }

        if (request.ProjectId is { } owner)
        {
            if (await projects.GetAsync(owner, cancellationToken) is null)
            {
                return this.BadRequest(new ValidationProblemDto(["There is no such project."]));
            }

            if ((await this.UsesAsync(cancellationToken)).Any(u => u.Process == process.Id && u.Use.ProjectId != owner))
            {
                return this.BadRequest(new ValidationProblemDto(["Another project uses it, so it stays for all."]));
            }
        }

        if (process.Revision != request.Revision)
        {
            return this.Conflict(new ValidationProblemDto(["Somebody else changed it in the meantime. Nothing is overwritten: copy your change and reload the page."]));
        }

        (process.Title, process.Yaml, process.ProjectId, process.Revision, process.UpdatedAt, process.UpdatedBy) =
            (definition.Title[..Math.Min(200, definition.Title.Length)], request.Yaml!, request.ProjectId, request.Revision + 1, DateTimeOffset.UtcNow, this.UserName);
        if (!await store.SaveAsync(process, cancellationToken))
        {
            return this.Conflict(new ValidationProblemDto(["Somebody else changed it at the same moment. Reload the page."]));
        }

        logger.LogInformation("Process {ProcessId} saved as revision {Revision}", process.Id, process.Revision);
        return this.Ok(ToDto(process, await this.UsesAsync(cancellationToken)));
    }

    private async Task<List<(Guid Process, ProcessUseDto Use)>> UsesAsync(CancellationToken cancellationToken) =>
        [.. (await projects.ListAsync(cancellationToken)).SelectMany(p => p.Backlogs.Where(b => b.ProcessId is not null).Select(b => (b.ProcessId!.Value, new ProcessUseDto(p.Id, p.Name, b.Id, b.Name))))];

    private static ProcessDto ToDto(ProcessRecord p, List<(Guid Process, ProcessUseDto Use)> uses) =>
        new(p.Id, p.Title, p.ProjectId, p.Yaml, p.Revision, p.UpdatedAt, p.UpdatedBy, [.. uses.Where(u => u.Process == p.Id).Select(u => u.Use)]);
}
