namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Workflow catalog endpoints: CRUD for declarative workflows (ADR 0011).
/// Every write validates the YAML with the workflow parser; invalid
/// definitions are rejected with the collected validation errors.
/// </summary>
[ApiController]
[Route("api/workflows")]
[Produces("application/json")]
public sealed class WorkflowsController(
    IWorkflowStore store,
    WorkflowLoader loader,
    ILogger<WorkflowsController> logger) : ControllerBase
{
    /// <summary>List all workflows of the catalog.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<WorkflowSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var workflows = await store.ListAsync(cancellationToken);
        return this.Ok(workflows.Select(CatalogMapper.ToSummaryDto).ToList());
    }

    /// <summary>Create a workflow in the catalog.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(WorkflowDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] SaveWorkflowRequest request, CancellationToken cancellationToken)
    {
        var errors = BasicValidationErrors(request);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        WorkflowLoadResult load;
        try
        {
            load = loader.Load(request.Yaml);
        }
        catch (WorkflowParseException ex)
        {
            return this.BadRequest(new ValidationProblemDto(ex.Errors));
        }

        var workflow = new Domain.WorkflowDefinition
        {
            Name = request.Name.Trim(),
            Description = request.Description,
            Version = string.IsNullOrWhiteSpace(request.Version) ? "1.0" : request.Version.Trim(),
            Yaml = request.Yaml,
            WorkflowId = load.Model.Id,
            Title = load.Model.Title,
        };

        await store.AddAsync(workflow, cancellationToken);
        logger.LogInformation("Created workflow {WorkflowCatalogId} ({WorkflowId})", workflow.Id, load.Model.Id);

        return this.CreatedAtAction(
            nameof(this.Get),
            new { id = workflow.Id },
            CatalogMapper.ToDetailDto(workflow, load.Graph));
    }

    /// <summary>Get a workflow with its YAML and graph model.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(WorkflowDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var workflow = await store.GetAsync(id, cancellationToken);
        if (workflow is null)
        {
            return this.NotFound();
        }

        return this.Ok(this.ToDetail(workflow, loader));
    }

    /// <summary>Update a workflow (name, description, version, YAML).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(WorkflowDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        Guid id, [FromBody] SaveWorkflowRequest request, CancellationToken cancellationToken)
    {
        var workflow = await store.GetAsync(id, cancellationToken);
        if (workflow is null)
        {
            return this.NotFound();
        }

        var errors = BasicValidationErrors(request);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        WorkflowLoadResult load;
        try
        {
            load = loader.Load(request.Yaml);
        }
        catch (WorkflowParseException ex)
        {
            return this.BadRequest(new ValidationProblemDto(ex.Errors));
        }

        workflow.Name = request.Name.Trim();
        workflow.Description = request.Description;
        workflow.Version = string.IsNullOrWhiteSpace(request.Version) ? workflow.Version : request.Version.Trim();
        workflow.Yaml = request.Yaml;
        workflow.WorkflowId = load.Model.Id;
        workflow.Title = load.Model.Title;

        await store.UpdateAsync(workflow, cancellationToken);
        return this.Ok(this.ToDetail(workflow, loader));
    }

    /// <summary>Delete a workflow from the catalog (fails while tasks still reference it).</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await store.DeleteAsync(id, cancellationToken);
        return result switch
        {
            WorkflowDeleteResult.Deleted => this.NoContent(),
            WorkflowDeleteResult.ReferencedByTasks => this.Conflict(new ValidationProblemDto(
                ["The workflow is still referenced by tasks and cannot be deleted."])),
            _ => this.NotFound(),
        };
    }

    /// <summary>Validate workflow YAML without storing it; returns errors and the graph model.</summary>
    [HttpPost("validate")]
    [ProducesResponseType(typeof(WorkflowValidationDto), StatusCodes.Status200OK)]
    public IActionResult Validate([FromBody] ValidateWorkflowRequest request)
    {
        try
        {
            var (model, graph) = loader.Validate(request.Yaml);
            return this.Ok(new WorkflowValidationDto(
                true, [], RunMapper.ToGraphDto(graph), model.Id, model.Title));
        }
        catch (WorkflowParseException ex)
        {
            return this.Ok(new WorkflowValidationDto(false, ex.Errors, Graph: null, null, null));
        }
    }

    private WorkflowDetailDto ToDetail(Domain.WorkflowDefinition workflow, WorkflowLoader loader) =>
        CatalogMapper.ToDetailDto(workflow, this.GraphOrNull(workflow, loader));

    private WorkflowGraph? GraphOrNull(Domain.WorkflowDefinition workflow, WorkflowLoader loader)
    {
        try
        {
            return loader.Validate(workflow.Yaml).Graph;
        }
        catch (WorkflowParseException)
        {
            // Stored YAML that no longer parses (format evolution): the detail
            // view still serves the YAML, only the graph preview is absent.
            return null;
        }
    }

    private static List<string> BasicValidationErrors(SaveWorkflowRequest request)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Yaml))
        {
            errors.Add("Yaml is required.");
        }

        return errors;
    }
}
