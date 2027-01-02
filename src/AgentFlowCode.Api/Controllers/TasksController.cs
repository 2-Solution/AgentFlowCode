namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Task and run endpoints: create a task from a YAML definition, list tasks,
/// start runs, observe the latest run and answer questions.
/// </summary>
[ApiController]
[Route("api/tasks")]
[Produces("application/json")]
public sealed class TasksController(
    IRunPersistence persistence,
    IOrchestrationService orchestration,
    IWorkflowStore workflowStore,
    IProjectStore projectStore,
    WorkflowLoader loader,
    IRunResults results,
    ICodingAgents codingAgents,
    ILogger<TasksController> logger) : ControllerBase
{
    /// <summary>
    /// Create a task from a backlog item of a project and start a run. The
    /// workflow is derived from the item's type through the backlog wiring
    /// (ADR 0013); the task never carries workflow YAML or a workflow choice.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(TaskCreatedResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateTask([FromBody] CreateTaskRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors.Add("Title is required.");
        }

        if (!string.IsNullOrWhiteSpace(request.BaseBranch) && !GitAddress.IsBranch(request.BaseBranch.Trim()))
        {
            errors.Add(NoBranch);
        }

        var project = request.ProjectId != default
            ? await projectStore.GetAsync(request.ProjectId, cancellationToken)
            : null;
        if (project is null)
        {
            errors.Add($"Project '{request.ProjectId}' does not exist.");
        }

        BacklogItem? item = null;
        if (request.BacklogItemId == default)
        {
            errors.Add("A task belongs to a ticket: 'backlogItemId' is missing.");
        }
        else if (project is not null)
        {
            item = await projectStore.GetBacklogItemAsync(request.BacklogItemId, cancellationToken);
            if (item is null || await projectStore.GetBacklogAsync(request.ProjectId, item.BacklogId, cancellationToken) is null)
            {
                errors.Add($"Backlog item '{request.BacklogItemId}' does not exist in this project.");
                item = null;
            }
            else if (await persistence.GetTaskForBacklogItemAsync(item.Id, cancellationToken) is { } attached)
            {
                // ADR 0023: one task per backlog item — the automation may
                // already have attached one.
                return this.Conflict(new ValidationProblemDto(
                    [$"Backlog item '{item.Id}' already has task '{attached.Id}' attached."]));
            }
        }

        // ADR 0013: the workflow comes from the backlog wiring, never from the request.
        Guid workflowCatalogId = default;
        if (errors.Count == 0 && item is not null)
        {
            workflowCatalogId = await projectStore.ResolveWorkflowIdAsync(item.Id, cancellationToken) ?? default;
            if (workflowCatalogId == default
                || await workflowStore.GetAsync(workflowCatalogId, cancellationToken) is not { } resolved)
            {
                errors.Add(
                    $"No workflow is wired for backlog items of type '{item.ItemTypeName}'"
                    + " and no default workflow is set on the backlog."
                    + " Wire the item type in the project's backlog mappings first.");
            }
            else
            {
                logger.LogInformation(
                    "Task for backlog item {BacklogItemId} (type {ItemTypeName}) resolves to workflow {WorkflowCatalogId}",
                    item.Id, item.ItemTypeName, workflowCatalogId);
            }
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var task = new TaskItem
        {
            Title = request.Title.Trim(),
            Description = request.Description,
            ProjectId = request.ProjectId,
            WorkflowId = workflowCatalogId,
            BacklogItemId = item?.Id,
            BaseBranch = string.IsNullOrWhiteSpace(request.BaseBranch) ? null : request.BaseBranch.Trim(),
        };

        await persistence.AddTaskAsync(task, cancellationToken);
        WorkflowRun run;
        try
        {
            run = await orchestration.StartRunAsync(task.Id, cancellationToken);
        }
        catch (Exception ex) when (ex is WorkflowInferenceException or InvalidOperationException)
        {
            // The task stays; the run did not start until the inference binding is fixed.
            return this.BadRequest(new ValidationProblemDto([ex.Message]));
        }

        // ADR 0023: a started run moves the task out of the created state.
        await persistence.UpdateTaskStateAsync(task.Id, TaskItemState.Started, cancellationToken);

        logger.LogInformation("Created task {TaskId} (workflow {WorkflowCatalogId}) and started run {RunId}",
            task.Id, task.WorkflowId, run.Id);

        var created = await persistence.GetTaskAsync(task.Id, cancellationToken);
        return this.CreatedAtAction(
            nameof(this.GetLatestRun),
            new { taskId = task.Id },
            new TaskCreatedResponse(RunMapper.ToTaskDto(created ?? task), run.Id, run.State.ToString()));
    }

    /// <summary>List all tasks.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TaskDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListTasks(CancellationToken cancellationToken)
    {
        var tasks = await persistence.ListTasksAsync(cancellationToken);
        var progress = await persistence.ListProgressAsync(cancellationToken);
        return this.Ok(tasks.Select(t => RunMapper.ToTaskDto(t) with { Run = RunMapper.ToDto(progress.GetValueOrDefault(t.Id)) }).ToList());
    }

    /// <summary>Get a task.</summary>
    [HttpGet("{taskId:guid}")]
    [ProducesResponseType(typeof(TaskDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTask(Guid taskId, CancellationToken cancellationToken)
    {
        var task = await persistence.GetTaskAsync(taskId, cancellationToken);
        return task is null ? this.NotFound() : this.Ok(RunMapper.ToTaskDto(task));
    }

    private const string NoBranch = "This is no name of a branch.";

    /// <summary>Start a new run of the task's workflow definition.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="baseBranch">Branch to start from and to go back to, kept with the task; left out, it stays as it is.</param>
    /// <param name="cancellationToken">Ends the request.</param>
    [HttpPost("{taskId:guid}/runs")]
    [ProducesResponseType(typeof(RunStartedResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> StartRun(Guid taskId, [FromQuery] string? baseBranch, CancellationToken cancellationToken)
    {
        var task = await persistence.GetTaskAsync(taskId, cancellationToken);
        if (task is null)
        {
            return this.NotFound();
        }

        if (baseBranch?.Trim() is { Length: > 0 } branch)
        {
            if (!GitAddress.IsBranch(branch))
            {
                return this.BadRequest(new ValidationProblemDto([NoBranch]));
            }

            await persistence.SetBaseBranchAsync(taskId, branch, cancellationToken);
        }

        WorkflowRun run;
        try
        {
            run = await orchestration.StartRunAsync(taskId, cancellationToken);
            await persistence.SetStartedByAsync(taskId, null, cancellationToken); // A person did it this time.
        }
        catch (Exception ex) when (ex is WorkflowInferenceException or InvalidOperationException)
        {
            return this.BadRequest(new ValidationProblemDto([ex.Message]));
        }

        // ADR 0023: a started run moves the task out of the created state.
        await persistence.UpdateTaskStateAsync(taskId, TaskItemState.Started, cancellationToken);

        return this.Accepted(new RunStartedResponse(run.Id, run.State.ToString()));
    }

    /// <summary>Get the latest run of a task, including graph model and events.</summary>
    [HttpGet("{taskId:guid}/runs/latest")]
    [ProducesResponseType(typeof(RunDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLatestRun(Guid taskId, CancellationToken cancellationToken)
    {
        return await this.AnswerAsync(taskId, await persistence.GetLatestRunAsync(taskId, cancellationToken), cancellationToken);
    }

    /// <summary>Get one run of a task, also an older one.</summary>
    [HttpGet("{taskId:guid}/runs/{runId:guid}")]
    [ProducesResponseType(typeof(RunDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRun(Guid taskId, Guid runId, CancellationToken cancellationToken) =>
        await this.AnswerAsync(taskId, await persistence.GetRunAsync(runId, cancellationToken) is { } run && run.TaskId == taskId ? run : null, cancellationToken);

    private async Task<IActionResult> AnswerAsync(Guid taskId, WorkflowRun? run, CancellationToken cancellationToken)
    {
        if (run is null)
        {
            return this.NotFound();
        }

        var task = await persistence.GetTaskAsync(taskId, cancellationToken);
        if (task is null)
        {
            return this.NotFound();
        }

        // The workflow the run began with; it may have been edited since.
        var graph = loader.Validate(run.WorkflowYaml.Length > 0 ? run.WorkflowYaml : task.Workflow!.Yaml).Graph;

        return this.Ok(RunMapper.ToRunDto(run, graph));
    }

    /// <summary>What every finished step of a run was given and answered (ADR 0039).</summary>
    [HttpGet("{taskId:guid}/runs/{runId:guid}/steps")]
    [ProducesResponseType(typeof(IReadOnlyList<RunStepDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListSteps(Guid taskId, Guid runId, CancellationToken cancellationToken)
    {
        if (await persistence.GetRunAsync(runId, cancellationToken) is not { } run || run.TaskId != taskId)
        {
            return this.NotFound();
        }

        var steps = await persistence.ListStepsAsync(runId, cancellationToken);
        return this.Ok(steps.Select(s => new RunStepDto(
            s.Id, s.NodeId, s.Number, s.Briefing, s.Answer, Handoff.Extract(s.Answer).Summary, s.StartedAt, s.CompletedAt)).ToList());
    }

    /// <summary>What the run changed in the code; no content when it has no code, or its copy is gone.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="runId">The run.</param>
    /// <param name="brief">For who reads it with little room: only the files, or one of them as text.</param>
    /// <param name="path">The one file.</param>
    /// <param name="cancellationToken">Ends the request.</param>
    [HttpGet("{taskId:guid}/runs/{runId:guid}/change")]
    [ProducesResponseType(typeof(CodeChange), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetChange(Guid taskId, Guid runId, [FromQuery] bool brief, [FromQuery] string? path, CancellationToken cancellationToken)
    {
        if (await persistence.GetRunAsync(runId, cancellationToken) is not { } run || run.TaskId != taskId)
        {
            return this.NotFound();
        }

        if (await orchestration.RepositoryOfAsync(runId, cancellationToken) is not { } repository || await codingAgents.ChangeOfAsync(repository, cancellationToken) is not { } change)
        {
            return this.NoContent();
        }

        return !brief ? this.Ok(change)
            : change.Files.FirstOrDefault(f => f.Path == path) is { } file ? this.Ok(new CodeFileTextDto(file.Path, file.State, file.ToString(20_000)))
            : this.Ok(change.Files.Select(f => new CodeFileTextDto(f.Path, f.State, null, f.AddedLines, f.RemovedLines)));
    }

    /// <summary>Screenshots, reports and designs the run left (ADR 0044).</summary>
    [HttpGet("{taskId:guid}/runs/{runId:guid}/results")]
    public async Task<IActionResult> ListResults(Guid taskId, Guid runId, CancellationToken cancellationToken) =>
        await persistence.GetRunAsync(runId, cancellationToken) is { } run && run.TaskId == taskId
            ? this.Ok(results.List(runId)) : this.NotFound();

    [HttpGet("{taskId:guid}/runs/{runId:guid}/results/{**path}")]
    public async Task<IActionResult> GetResult(Guid taskId, Guid runId, string path, CancellationToken cancellationToken) =>
        await persistence.GetRunAsync(runId, cancellationToken) is { } run && run.TaskId == taskId && results.Find(runId, path) is { } file
            ? this.PhysicalFile(file, "application/octet-stream") : this.NotFound();

    /// <summary>Repeat the failed step of a run; finished steps are not done again.</summary>
    [HttpPost("{taskId:guid}/runs/{runId:guid}/resume")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Resume(Guid taskId, Guid runId, CancellationToken cancellationToken)
    {
        if (await persistence.GetRunAsync(runId, cancellationToken) is not { } run || run.TaskId != taskId)
        {
            return this.NotFound();
        }

        try
        {
            await orchestration.ResumeRunAsync(runId, cancellationToken);
            return this.Accepted();
        }
        catch (Exception ex) when (ex is InvalidOperationException or WorkflowInferenceException)
        {
            return this.Conflict(new ValidationProblemDto([ex.Message]));
        }
    }

    /// <summary>Answer an open question of a run.</summary>
    [HttpPost("{taskId:guid}/runs/{runId:guid}/questions/{questionId:guid}/answer")]
    [ProducesResponseType(typeof(QuestionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AnswerQuestion(
        Guid taskId, Guid runId, Guid questionId,
        [FromBody] AnswerQuestionRequest request,
        CancellationToken cancellationToken)
    {
        var run = await persistence.GetRunAsync(runId, cancellationToken);
        if (run is null || run.TaskId != taskId)
        {
            return this.NotFound();
        }

        var question = run.Questions.FirstOrDefault(q => q.Id == questionId);
        if (question is null)
        {
            return this.NotFound();
        }

        // Choice questions answer with a choice, free-text questions (ADR
        // 0024) with the typed answer; a choice question with the free-text
        // fallback (ADR 0029) accepts either field. The stored choices decide.
        var isFreeText = System.Text.Json.JsonSerializer
            .Deserialize<IReadOnlyList<string>>(question.ChoicesJson) is not { Count: > 0 };
        var answer = isFreeText ? request.Answer : request.Choice ?? request.Answer;

        if (string.IsNullOrWhiteSpace(answer))
        {
            return this.BadRequest(new ValidationProblemDto([isFreeText
                ? "Answer is required for a free-text question."
                : "Choice (or a free-text answer) is required."]));
        }

        try
        {
            var answered = await orchestration.AnswerQuestionAsync(runId, questionId, answer, this.User.Identity?.Name,
                Guid.TryParse(this.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId) ? userId : null, cancellationToken);
            return this.Ok(RunMapper.ToQuestionDto(answered));
        }
        catch (InvalidQuestionChoiceException ex)
        {
            return this.BadRequest(new ValidationProblemDto([ex.Message]));
        }
        catch (InvalidQuestionAnswerException ex)
        {
            return this.BadRequest(new ValidationProblemDto([ex.Message]));
        }
        catch (InvalidOperationException ex)
        {
            return this.Conflict(new ValidationProblemDto([ex.Message]));
        }
    }
}
