namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Processes;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;

/// <summary>Work that comes again and again (ADR 0068).</summary>
[ApiController]
[Route("api/projects/{projectId:guid}/recurring")]
[Produces("application/json")]
public sealed class RecurringController(
    IRecurringStore store, IProjectStore projects, IWorkflowStore workflows, IStepTypeStore stepTypes, RecurringDesk desk, ILogger<RecurringController> logger) : ControllerBase
{
    private const int MaxDescription = 3000;

    [HttpGet]
    public async Task<IActionResult> List(Guid projectId, CancellationToken cancellationToken) =>
        await projects.GetAsync(projectId, cancellationToken) is null ? this.NotFound()
        : this.Ok(new RecurringResponse(
            [.. (await store.ListAsync(projectId, cancellationToken)).Select(ToDto)],
            [.. RecurringTemplates.All.Select(t => new RecurringTemplateDto(t.Title, t.Description, t.On, t.Cron, t.CheckId, t.CheckYaml))], RecurringDesk.Triggers));

    [HttpPost]
    public Task<IActionResult> Add(Guid projectId, [FromBody] SaveRecurringRequest request, CancellationToken cancellationToken) =>
        this.SaveAsync(new RecurringWork { ProjectId = projectId }, request, cancellationToken);

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Save(Guid projectId, Guid id, [FromBody] SaveRecurringRequest request, CancellationToken cancellationToken) =>
        await this.FindAsync(projectId, id, cancellationToken) is { } work ? await this.SaveAsync(work, request, cancellationToken) : this.NotFound();

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid projectId, Guid id, CancellationToken cancellationToken) =>
        await store.DeleteAsync(projectId, id, cancellationToken) ? this.NoContent() : this.NotFound();

    /// <summary>Makes it due now; the check and the order of things stay the same.</summary>
    [HttpPost("{id:guid}/now")]
    public async Task<IActionResult> Now(Guid projectId, Guid id, CancellationToken cancellationToken)
    {
        if (await this.FindAsync(projectId, id, cancellationToken) is not { } work)
        {
            return this.NotFound();
        }

        if (!work.IsOn)
        {
            return this.Conflict(new ValidationProblemDto(["It is switched off."]));
        }

        await desk.MakeDueAsync(work, cancellationToken);
        return this.Ok(ToDto((await this.FindAsync(projectId, id, cancellationToken))!));
    }

    private async Task<RecurringWork?> FindAsync(Guid projectId, Guid id, CancellationToken cancellationToken) =>
        (await store.ListAsync(projectId, cancellationToken)).FirstOrDefault(w => w.Id == id);

    private async Task<IActionResult> SaveAsync(RecurringWork work, SaveRecurringRequest request, CancellationToken cancellationToken)
    {
        if (await projects.GetAsync(work.ProjectId, cancellationToken) is not { } project)
        {
            return this.NotFound();
        }

        (work.Title, work.Description, work.BacklogId, work.WorkflowId, work.RepositoryIds) =
            (request.Title?.Trim() ?? string.Empty, request.Description?.Trim() ?? string.Empty, request.BacklogId, request.WorkflowId, [.. request.RepositoryIds ?? []]);
        (work.On, work.IsOn, work.UpdatedAt, work.UpdatedBy) = (request.On ?? string.Empty, request.IsOn, DateTimeOffset.UtcNow, this.User.Identity?.Name);
        (work.Cron, work.Zone) = work.On == EventKinds.Schedule ? (Text(request.Cron), Text(request.Zone)) : (null, null);
        (work.CheckStep, work.CheckWith) = (Text(request.CheckStep), request.CheckStep is null ? [] : new(request.CheckWith ?? new Dictionary<string, string>()));

        var problems = new List<string>();
        if (RecurringDesk.WhyNot(work) is { } problem)
        {
            problems.Add(problem);
        }

        if (work.Title.Length > 200 || work.Description.Length is 0 or > MaxDescription)
        {
            problems.Add($"It needs a title of up to 200 characters, and a text of up to {MaxDescription} that says what to do.");
        }

        var backlog = project.Backlogs.FirstOrDefault(b => b.Id == work.BacklogId);
        if (backlog is not { SourceType: BacklogSourceType.Local })
        {
            problems.Add("Choose a backlog of the project that is kept here; new tickets cannot be made at a tracker.");
        }
        else if (work.On is RecurringDesk.CycleStarted or RecurringDesk.CycleEnded && backlog.ProcessId is null)
        {
            problems.Add("Only a backlog with a process that has a rhythm has cycles.");
        }

        if (work.RepositoryIds.Exists(id => project.Repositories.All(r => r.Id != id)))
        {
            problems.Add("Choose repositories of the project.");
        }

        if (await workflows.GetAsync(work.WorkflowId, cancellationToken) is not { } workflow || (workflow.ProjectId is { } owner && owner != project.Id) || BacklogWork.IsForBacklog(workflow))
        {
            problems.Add("Choose a workflow for tickets that the project can use.");
        }

        if (work.CheckStep is { } check)
        {
            await this.CheckAsync(project.Id, check, work.CheckWith, problems, cancellationToken);
        }

        if (problems.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(problems));
        }

        await store.SaveAsync(work, cancellationToken);
        logger.LogInformation("Recurring work {WorkId} saved", work.Id);
        return this.Ok(ToDto((await this.FindAsync(project.Id, work.Id, cancellationToken))!));
    }

    private async Task CheckAsync(Guid projectId, string check, Dictionary<string, string> with, List<string> problems, CancellationToken cancellationToken)
    {
        var stored = (await stepTypes.ListAsync(cancellationToken)).FirstOrDefault(v => v.Key == check);
        if (stored is null && RecurringTemplates.CheckOf(check) is { } template && problems.Count == 0)
        {
            // Our own text, so that no right to write programs is needed for it.
            template.CreatedBy = this.User.Identity?.Name;
            await stepTypes.AddAsync(template, cancellationToken);
            stored = template;
        }

        if (stored is null || (stored.ProjectId is { } owner && owner != projectId))
        {
            problems.Add($"There is no step type '{check}' for this project.");
            return;
        }

        var type = StepDefinition.Parse(stored.Yaml);
        if (type.IsAgent || !type.Results.Any(r => r.Name == RecurringDesk.WorkResult && r.Type == StepValue.YesNo))
        {
            problems.Add($"A check is a script with the yes/no result '{RecurringDesk.WorkResult}'.");
        }

        problems.AddRange(type.Inputs.Select(i => i.WhyNot(with.GetValueOrDefault(i.Name))).OfType<string>());
        problems.AddRange(with.Keys.Where(k => type.Inputs.All(i => i.Name != k)).Select(k => $"The check has no field '{k}'."));
    }

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static RecurringDto ToDto(RecurringWork w) => new(
        w.Id, w.Title, w.Description, w.BacklogId, w.WorkflowId, w.RepositoryIds, w.On, w.Cron, w.Zone, w.CheckStep, w.CheckWith, w.IsOn, w.IsOn ? RecurringDesk.NextOf(w, DateTimeOffset.UtcNow) : null, w.UpdatedBy,
        [.. w.Turns.Select(t => new RecurringTurnDto(t.RepositoryId, t.IsDue, t.At, t.Note, t.ItemId))]);
}
