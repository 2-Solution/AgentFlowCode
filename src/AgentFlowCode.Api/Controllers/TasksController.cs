namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Orchestration;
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
    WorkflowLoader loader,
    ILogger<TasksController> logger) : ControllerBase
{
    /// <summary>Create a task from a YAML workflow definition and start a run.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(TaskCreatedResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateTask([FromBody] CreateTaskRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return this.BadRequest(new ValidationProblemDto(["Name is required."]));
        }

        WorkflowLoadResult load;
        try
        {
            load = new WorkflowLoader(loader.WorkflowFactory).Load(request.Yaml);
        }
        catch (WorkflowParseException ex)
        {
            return this.BadRequest(new ValidationProblemDto(ex.Errors));
        }

        var task = new TaskItem
        {
            Title = request.Name.Trim(),
            Description = request.Description,
            Workflow = new WorkflowDefinition
            {
                Name = load.Model.Title,
                Yaml = request.Yaml,
                WorkflowId = load.Model.Id,
                Title = load.Model.Title,
            },
        };

        await persistence.AddTaskAsync(task, cancellationToken);
        var run = await orchestration.StartRunAsync(task.Id, cancellationToken);

        logger.LogInformation("Created task {TaskId} (workflow {WorkflowId}) and started run {RunId}",
            task.Id, load.Model.Id, run.Id);

        return this.CreatedAtAction(
            nameof(this.GetLatestRun),
            new { taskId = task.Id },
            new TaskCreatedResponse(RunMapper.ToTaskDto(task), run.Id, run.State.ToString()));
    }

    /// <summary>List all tasks.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TaskDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListTasks(CancellationToken cancellationToken)
    {
        var tasks = await persistence.ListTasksAsync(cancellationToken);
        return this.Ok(tasks.Select(RunMapper.ToTaskDto).ToList());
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

    /// <summary>Start a new run of the task's workflow definition.</summary>
    [HttpPost("{taskId:guid}/runs")]
    [ProducesResponseType(typeof(RunStartedResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> StartRun(Guid taskId, CancellationToken cancellationToken)
    {
        var task = await persistence.GetTaskAsync(taskId, cancellationToken);
        if (task is null)
        {
            return this.NotFound();
        }

        var run = await orchestration.StartRunAsync(taskId, cancellationToken);
        return this.Accepted(new RunStartedResponse(run.Id, run.State.ToString()));
    }

    /// <summary>Get the latest run of a task, including graph model and events.</summary>
    [HttpGet("{taskId:guid}/runs/latest")]
    [ProducesResponseType(typeof(RunDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLatestRun(Guid taskId, CancellationToken cancellationToken)
    {
        var run = await persistence.GetLatestRunAsync(taskId, cancellationToken);
        if (run is null)
        {
            return this.NotFound();
        }

        var task = await persistence.GetTaskAsync(taskId, cancellationToken);
        if (task is null)
        {
            return this.NotFound();
        }

        var graph = new WorkflowLoader(loader.WorkflowFactory).Load(task.Workflow!.Yaml).Graph;

        return this.Ok(RunMapper.ToRunDto(run, graph));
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

        if (string.IsNullOrWhiteSpace(request.Choice))
        {
            return this.BadRequest(new ValidationProblemDto(["Choice is required."]));
        }

        try
        {
            var answered = await orchestration.AnswerQuestionAsync(runId, questionId, request.Choice, cancellationToken);
            return this.Ok(new QuestionDto(
                answered.Id, answered.NodeId, answered.Prompt,
                System.Text.Json.JsonSerializer.Deserialize<IReadOnlyList<string>>(answered.ChoicesJson) ?? [],
                answered.Mode.ToString(), answered.Answer, answered.AskedAt, answered.AnsweredAt,
                answered.AutoAnswered));
        }
        catch (InvalidQuestionChoiceException ex)
        {
            return this.BadRequest(new ValidationProblemDto([ex.Message]));
        }
        catch (InvalidOperationException ex)
        {
            return this.Conflict(new ValidationProblemDto([ex.Message]));
        }
    }
}
