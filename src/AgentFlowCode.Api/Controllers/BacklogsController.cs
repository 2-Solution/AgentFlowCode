namespace AgentFlowCode.Api.Controllers;

using System.Text.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;

/// <summary>Planning a backlog: runs over it, their proposals, and what a person decides (ADR 0045, 0046).</summary>
[ApiController]
[Route("api")]
public sealed class BacklogsController(
    BacklogServices backlogs, IOrchestrationService orchestration) : ControllerBase
{
    private string UserName => this.User.Identity?.Name ?? "unknown";

    [HttpPost("projects/{projectId:guid}/backlogs/{backlogId:guid}/runs")]
    public async Task<IActionResult> Start(Guid projectId, Guid backlogId, [FromBody] StartBacklogRunRequest request, CancellationToken cancellationToken)
    {
        if (await backlogs.Projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is not { } backlog)
        {
            return this.NotFound();
        }

        if (await backlogs.Workflows.GetAsync(request.WorkflowId, cancellationToken) is not { } workflow || !BacklogWork.IsForBacklog(workflow))
        {
            return this.BadRequest(new ValidationProblemDto(["Choose a workflow that works on a backlog."]));
        }

        await backlogs.Mirror.RefreshAsync(backlog, cancellationToken);
        var open = (await backlogs.Items.ListAsync(backlogId, cancellationToken))
            .Where(i => i.State is BacklogItemState.Open or BacklogItemState.InProgress && request.ItemIds?.Contains(i.Id) != false).Take(MaxItems).ToList();
        if (open.Count == 0)
        {
            return this.BadRequest(new ValidationProblemDto(["The backlog has no open items."]));
        }

        var task = new TaskItem
        {
            Title = $"{workflow.Title ?? workflow.Name}: {backlog.Name}",
            Description = $"{open.Count} open items of the backlog '{backlog.Name}'.",
            ProjectId = projectId,
            WorkflowId = workflow.Id,
            BacklogId = backlogId,
            BacklogItemIds = [.. open.Select(i => i.Id)],
        };
        await backlogs.Runs.AddTaskAsync(task, cancellationToken);
        try
        {
            var run = await orchestration.StartRunAsync(task.Id, cancellationToken);
            await backlogs.Runs.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);
            return this.Ok(new TaskCreatedResponse(RunMapper.ToTaskDto((await backlogs.Runs.GetTaskAsync(task.Id, cancellationToken))!), run.Id, run.State.ToString()));
        }
        catch (Exception e) when (e is WorkflowInferenceException or InvalidOperationException)
        {
            return this.BadRequest(new ValidationProblemDto([e.Message]));
        }
    }

    [HttpPut("projects/{projectId:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}/plan")]
    public async Task<IActionResult> PlanItem(
        Guid projectId, Guid backlogId, Guid itemId, [FromBody] PlanItemRequest request, CancellationToken cancellationToken)
    {
        if (await this.FindAsync(projectId, backlogId, itemId, cancellationToken) is not var (backlog, item))
        {
            return this.NotFound();
        }

        if (!Enum.TryParse<BacklogWorker>(request.WorkedBy, ignoreCase: true, out var worker) || request.Wave is < 1 or > BacklogPlan.MaxWave
            || (request.WorkflowId is { } id && (await backlogs.Workflows.GetAsync(id, cancellationToken) is not { } workflow || BacklogWork.IsForBacklog(workflow))))
        {
            return this.BadRequest(new ValidationProblemDto([$"A wave is a number from 1 to {BacklogPlan.MaxWave}, an item is done by agents or a person, and its workflow must be one for tickets."]));
        }

        var entry = new PlanEntry(
            item.Id, BacklogPlan.KeyOf(item), item.Title, request.Wave ?? 0, item.DependsOn, worker,
            worker == BacklogWorker.Person && !string.IsNullOrWhiteSpace(request.AssignedTo) ? request.AssignedTo.Trim()[..Math.Min(200, request.AssignedTo.Trim().Length)] : null,
            request.WorkflowId, [], null);
        return this.Answer(await backlogs.Desk.PlanItemAsync(backlog, item, entry, item.Rank, this.Actor(item), cancellationToken), item);
    }

    [HttpPut("projects/{projectId:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}/state")]
    public async Task<IActionResult> SetState(
        Guid projectId, Guid backlogId, Guid itemId, [FromBody] SetItemStateRequest request, CancellationToken cancellationToken)
    {
        if (await this.FindAsync(projectId, backlogId, itemId, cancellationToken) is not var (backlog, item))
        {
            return this.NotFound();
        }

        if (backlog.ProcessId is not null)
        {
            return this.Conflict(new ValidationProblemDto(["This backlog has a process; move the ticket there."]));
        }

        return Enum.TryParse<BacklogItemState>(request.State, ignoreCase: true, out var state) && Enum.IsDefined(state)
            ? this.Answer(await backlogs.Desk.UpdateTicketAsync(backlog, item, state, null, this.Actor(item), cancellationToken), item)
            : this.BadRequest(new ValidationProblemDto([$"'{request.State}' is no state of an item."]));
    }

    [HttpGet("projects/{projectId:guid}/backlogs/{backlogId:guid}/changes")]
    public async Task<IActionResult> Changes(Guid projectId, Guid backlogId, CancellationToken cancellationToken) =>
        await backlogs.Projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is null
            ? this.NotFound()
            : this.Ok((await backlogs.Desk.Plans.ListChangesAsync(backlogId, cancellationToken))
                .Select(c => new BacklogChangeDto(c.At, c.ItemTitle, c.By, c.RunId is not null, c.What, c.Before, c.After, c.Problem, c.ItemId)));

    /// <summary>
    /// All items as they are kept here, also the closed ones, with what links them. Asks no
    /// tracker and starts nothing, so a page may read it every few seconds (ADR 0061).
    /// </summary>
    [HttpGet("projects/{projectId:guid}/backlogs/{backlogId:guid}/items/kept")]
    public async Task<IActionResult> Kept(Guid projectId, Guid backlogId, CancellationToken cancellationToken)
    {
        if (await backlogs.Projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is not { } backlog)
        {
            return this.NotFound();
        }

        var items = await backlogs.Items.ListAsync(backlogId, cancellationToken);
        var related = BacklogLinks.Of(items);
        var tasks = await backlogs.Runs.ListItemRunsAsync([.. items.Select(i => i.Id)], cancellationToken);
        var progress = await backlogs.Runs.ListProgressAsync(cancellationToken);
        return this.Ok(items.Select(i =>
        {
            var task = tasks.TryGetValue(i.Id, out var found) ? found.TaskId : (Guid?)null;
            var run = task is { } id ? RunMapper.ToDto(progress.GetValueOrDefault(id)) : null;
            return CatalogMapper.ToDto(i) with
            {
                TaskId = task, TaskState = task is null ? null : (run is null ? TaskItemState.Created : TaskItemState.Started).ToString(), Run = run,
                Related = [.. related[i.Id]], Url = BacklogLinks.AddressOf(backlog, i),
            };
        }));
    }

    /// <summary>A person changes the text of an item, or what it is a part of.</summary>
    [HttpPut("projects/{projectId:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}")]
    public async Task<IActionResult> Edit(Guid projectId, Guid backlogId, Guid itemId, [FromBody] SaveBacklogItemRequest request, CancellationToken cancellationToken)
    {
        if (await this.FindAsync(projectId, backlogId, itemId, cancellationToken) is not var (backlog, item))
        {
            return this.NotFound();
        }

        if (backlog.SourceType != BacklogSourceType.Local)
        {
            return this.Conflict(new ValidationProblemDto(["This item belongs to its tracker; change it there."]));
        }

        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 300 || request.Description?.Length > 4000 || request.ItemTypeName?.Length > 100)
        {
            return this.BadRequest(new ValidationProblemDto(["An item needs a title of up to 300 characters; its description has up to 4000."]));
        }

        if (request.ParentId is { } parent && !BacklogLinks.MayBePartOf(item.Id, parent, await backlogs.Items.ListAsync(backlogId, cancellationToken)))
        {
            return this.BadRequest(new ValidationProblemDto(["An item can only be a part of another one of the same backlog, and not of its own parts."]));
        }

        await backlogs.Desk.EditAsync(
            item, request.Title.Trim(), request.Description, string.IsNullOrWhiteSpace(request.ItemTypeName) ? item.ItemTypeName : request.ItemTypeName.Trim(), request.ParentId, this.Actor(item), cancellationToken);
        return this.Ok(CatalogMapper.ToDto(item));
    }

    /// <summary>The items of a run over a backlog and how far each one is.</summary>
    [HttpGet("tasks/{taskId:guid}/backlog")]
    public async Task<IActionResult> Progress(Guid taskId, CancellationToken cancellationToken)
    {
        if (await backlogs.Runs.GetTaskAsync(taskId, cancellationToken) is not { BacklogId: { } backlogId } task)
        {
            return this.NotFound();
        }

        var states = await backlogs.Runs.ListItemRunsAsync(task.BacklogItemIds, cancellationToken);
        return this.Ok((await backlogs.Items.ListAsync(backlogId, cancellationToken)).Where(i => task.BacklogItemIds.Contains(i.Id))
            .Select(i => new BacklogProgressDto(
                CatalogMapper.ToDto(i) with { TaskId = states.TryGetValue(i.Id, out var found) ? found.TaskId : null }, states.TryGetValue(i.Id, out var run) ? run.State?.ToString() : null)));
    }

    [HttpGet("tasks/{taskId:guid}/runs/{runId:guid}/plan")]
    public async Task<IActionResult> GetPlan(Guid taskId, Guid runId, CancellationToken cancellationToken) =>
        await this.ProposalAsync(taskId, runId, cancellationToken) is var (task, proposal)
            ? this.Ok(await this.ToDtoAsync(task, proposal, cancellationToken)) : this.NotFound();

    /// <summary>A person changes the proposal before it is approved.</summary>
    [HttpPut("tasks/{taskId:guid}/runs/{runId:guid}/plan")]
    public async Task<IActionResult> SavePlan(Guid taskId, Guid runId, [FromBody] SavePlanRequest request, CancellationToken cancellationToken)
    {
        if (await this.ProposalAsync(taskId, runId, cancellationToken) is not var (task, proposal))
        {
            return this.NotFound();
        }

        if (proposal.AppliedAt is not null)
        {
            return this.Conflict(new ValidationProblemDto(["This plan is in the backlog already; change the items there."]));
        }

        // Only what may be changed is taken; names and texts come from the stored plan.
        var known = JsonSerializer.Deserialize<List<PlanEntry>>(proposal.EntriesJson)!.ToDictionary(e => e.ItemId);
        var choices = (await this.ChoicesAsync(task, cancellationToken)).Select(w => w.Id).ToHashSet();
        var entries = request.Entries.Where(e => known.ContainsKey(e.ItemId)).DistinctBy(e => e.ItemId).Select(e => known[e.ItemId] with
        {
            Wave = e.Wave, DependsOn = e.DependsOn, By = e.By, AssignedTo = e.AssignedTo, Labels = e.Labels,
            WorkflowId = e.WorkflowId is { } id && choices.Contains(id) ? id : null,
        }).ToList();
        if (entries.Count != known.Count)
        {
            return this.BadRequest(new ValidationProblemDto(["The plan must hold every item it had."]));
        }

        var (tidy, notes) = BacklogPlan.Tidy(entries);
        proposal.EntriesJson = JsonSerializer.Serialize(tidy);
        proposal.Notes = [.. proposal.Notes.Where(n => n.StartsWith("Refused", StringComparison.Ordinal)), .. notes];
        proposal.ChangedBy = this.UserName;
        await backlogs.Desk.Plans.SaveProposalAsync(proposal, cancellationToken);
        return this.Ok(await this.ToDtoAsync(task, proposal, cancellationToken));
    }

    private const int MaxItems = 200;

    private BacklogActor Actor(BacklogItem item) => new(null, this.UserName, null, [item.Id]);

    private IActionResult Answer(string? problem, BacklogItem item) =>
        problem is null ? this.Ok(CatalogMapper.ToDto(item)) : this.Conflict(new ValidationProblemDto([problem]));

    private async Task<(ProjectBacklog Backlog, BacklogItem Item)?> FindAsync(Guid projectId, Guid backlogId, Guid itemId, CancellationToken cancellationToken) =>
        await backlogs.Projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is { } backlog
        && await backlogs.Items.GetAsync(itemId, cancellationToken) is { } item && item.BacklogId == backlogId
            ? (backlog, item) : null;

    private async Task<(TaskItem Task, BacklogProposal Proposal)?> ProposalAsync(Guid taskId, Guid runId, CancellationToken cancellationToken) =>
        await backlogs.Runs.GetTaskAsync(taskId, cancellationToken) is { } task
        && await backlogs.Runs.GetRunAsync(runId, cancellationToken) is { } run && run.TaskId == taskId
        && await backlogs.Desk.Plans.GetProposalAsync(runId, cancellationToken) is { } proposal
            ? (task, proposal) : null;

    private async Task<IReadOnlyList<WorkflowDefinition>> ChoicesAsync(TaskItem task, CancellationToken cancellationToken) =>
        BacklogWork.TicketWorkflows(await backlogs.Workflows.ListAsync(cancellationToken), task.ProjectId ?? Guid.Empty);

    private async Task<BacklogPlanDto> ToDtoAsync(TaskItem task, BacklogProposal proposal, CancellationToken cancellationToken) => new(
        JsonSerializer.Deserialize<List<PlanEntry>>(proposal.EntriesJson)!, proposal.Notes, proposal.ChangedBy, proposal.AppliedAt,
        [.. (await this.ChoicesAsync(task, cancellationToken)).Select(w => new WorkflowChoiceDto(w.Id, w.Name))]);
}
