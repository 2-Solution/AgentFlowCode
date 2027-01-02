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

        (WorkflowDefinitionModel Model, WorkflowGraph Graph) load;
        try
        {
            load = await loader.CheckAsync(request.Yaml, null, cancellationToken);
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

        await store.AddAsync(workflow, this.User.Identity?.Name, cancellationToken);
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
        Guid id, [FromBody] SaveWorkflowRequest request, CancellationToken cancellationToken, [FromQuery] int? basedOn = null)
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

        (WorkflowDefinitionModel Model, WorkflowGraph Graph) load;
        try
        {
            load = await loader.CheckAsync(request.Yaml, workflow.ProjectId, cancellationToken);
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

        return await this.SaveAsync(workflow, basedOn, null, cancellationToken);
    }

    /// <summary>
    /// Save which cards of the workflow were moved (ADR 0032): node id to
    /// [columns, rows] away from the automatic position. An empty object
    /// places every card automatically again.
    /// </summary>
    [HttpPut("{id:guid}/layout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SaveLayout(
        Guid id, [FromBody] Dictionary<string, double[]> layout, CancellationToken cancellationToken)
    {
        if (layout.Count > 500 || layout.Any(l => l.Key.Length is 0 or > 200 || l.Value is not { Length: 2 } at || at.Any(v => Math.Abs(v) > 1000)))
        {
            return this.BadRequest(new ValidationProblemDto(["Each entry needs a node id and two numbers (columns, rows) between -1000 and 1000."]));
        }

        var json = layout.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(layout);
        return await store.SetLayoutAsync(id, json, cancellationToken) ? this.NoContent() : this.NotFound();
    }

    /// <summary>Who changed the workflow and when, newest first (ADR 0041).</summary>
    [HttpGet("{id:guid}/revisions")]
    public async Task<IReadOnlyList<WorkflowRevisionDto>> ListRevisions(Guid id, CancellationToken cancellationToken)
    {
        var revisions = await store.ListRevisionsAsync(id, cancellationToken);
        if (revisions.Count > 0 || await store.GetAsync(id, cancellationToken) is not { } workflow)
        {
            return [.. revisions.Select(r => WorkflowRevisionDto.Of(r, withYaml: false))];
        }

        // Not changed since the history exists.
        return [WorkflowRevisionDto.Of(Current(workflow), withYaml: false)];
    }

    /// <summary>A state of the workflow with its YAML.</summary>
    [HttpGet("{id:guid}/revisions/{number:int}")]
    public async Task<IActionResult> GetRevision(Guid id, int number, CancellationToken cancellationToken)
    {
        var revision = await store.GetRevisionAsync(id, number, cancellationToken);
        if (revision is null && number == 1 && await store.GetAsync(id, cancellationToken) is { Revision: 0 } workflow)
        {
            revision = Current(workflow);
        }

        return revision is null ? this.NotFound() : this.Ok(WorkflowRevisionDto.Of(revision, withYaml: true));
    }

    /// <summary>Makes an earlier state the current one, as a new revision.</summary>
    [HttpPost("{id:guid}/revisions/{number:int}/restore")]
    public async Task<IActionResult> Restore(Guid id, int number, CancellationToken cancellationToken)
    {
        var workflow = await store.GetAsync(id, cancellationToken);
        var revision = await store.GetRevisionAsync(id, number, cancellationToken);
        if (workflow is null || revision is null)
        {
            return this.NotFound();
        }

        try
        {
            var (model, _) = await loader.CheckAsync(revision.Yaml, workflow.ProjectId, cancellationToken);
            (workflow.WorkflowId, workflow.Title) = (model.Id, model.Title);
        }
        catch (WorkflowParseException ex)
        {
            return this.BadRequest(new ValidationProblemDto(["This state is not valid any more.", .. ex.Errors]));
        }

        (workflow.Name, workflow.Description, workflow.Version, workflow.Yaml) = (revision.Name, revision.Description, revision.Version, revision.Yaml);
        return await this.SaveAsync(workflow, null, number, cancellationToken);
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
    public async Task<IActionResult> Validate([FromBody] ValidateWorkflowRequest request, CancellationToken cancellationToken, [FromQuery] Guid? projectId = null)
    {
        try
        {
            var (model, graph) = await loader.CheckAsync(request.Yaml, projectId, cancellationToken);
            return this.Ok(new WorkflowValidationDto(
                true, [], RunMapper.ToGraphDto(graph), model.Id, model.Title));
        }
        catch (WorkflowParseException ex)
        {
            return this.Ok(new WorkflowValidationDto(false, ex.Errors, Graph: null, null, null));
        }
    }

    /// <summary>Get the structured (non-YAML) form of a workflow for the structured editor.</summary>
    [HttpGet("{id:guid}/spec")]
    [ProducesResponseType(typeof(WorkflowSpec), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSpec(Guid id, CancellationToken cancellationToken)
    {
        var workflow = await store.GetAsync(id, cancellationToken);
        if (workflow is null)
        {
            return this.NotFound();
        }

        try
        {
            var (model, _) = loader.Validate(workflow.Yaml);
            return this.Ok(WorkflowYamlWriter.ToSpec(model));
        }
        catch (WorkflowParseException ex)
        {
            return this.BadRequest(new ValidationProblemDto(ex.Errors));
        }
    }

    /// <summary>
    /// Replace a workflow through its structured form: the spec is rendered to
    /// YAML, validated by the parser, then stored.
    /// </summary>
    [HttpPut("{id:guid}/spec")]
    [ProducesResponseType(typeof(WorkflowDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSpec(
        Guid id, [FromBody] WorkflowSpec spec, CancellationToken cancellationToken, [FromQuery] int? basedOn = null)
    {
        var workflow = await store.GetAsync(id, cancellationToken);
        if (workflow is null)
        {
            return this.NotFound();
        }

        var errors = SpecValidationErrors(spec);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var yaml = WorkflowYamlWriter.Write(spec);
        (WorkflowDefinitionModel Model, WorkflowGraph Graph) load;
        try
        {
            load = await loader.CheckAsync(yaml, workflow.ProjectId, cancellationToken);
        }
        catch (WorkflowParseException ex)
        {
            return this.BadRequest(new ValidationProblemDto(ex.Errors));
        }

        workflow.Yaml = yaml;
        workflow.WorkflowId = load.Model.Id;
        workflow.Title = load.Model.Title;
        return await this.SaveAsync(workflow, basedOn, null, cancellationToken);
    }

    /// <summary>
    /// Render a structured spec to YAML without storing it; returns the YAML
    /// plus the validation result (errors and the graph model) so the
    /// structured editor can show YAML and graph preview from one call.
    /// </summary>
    [HttpPost("render")]
    [ProducesResponseType(typeof(WorkflowRenderDto), StatusCodes.Status200OK)]
    public IActionResult Render([FromBody] WorkflowSpec spec)
    {
        var errors = SpecValidationErrors(spec);
        if (errors.Count > 0)
        {
            return this.Ok(new WorkflowRenderDto(string.Empty, false, errors, Graph: null));
        }

        var yaml = WorkflowYamlWriter.Write(spec);
        try
        {
            var (model, graph) = loader.Validate(yaml);
            return this.Ok(new WorkflowRenderDto(
                yaml, true, [], RunMapper.ToGraphDto(graph), model.Id, model.Title));
        }
        catch (WorkflowParseException ex)
        {
            return this.Ok(new WorkflowRenderDto(yaml, false, ex.Errors, Graph: null));
        }
    }

    private static Domain.WorkflowRevision Current(Domain.WorkflowDefinition workflow) => new()
    {
        WorkflowId = workflow.Id,
        Number = 1,
        Name = workflow.Name,
        Description = workflow.Description,
        Version = workflow.Version,
        Yaml = workflow.Yaml,
        ChangedAt = workflow.UpdatedAt,
    };

    /// <summary>Saves unless someone else did since the revision the change is based on.</summary>
    private async Task<IActionResult> SaveAsync(
        Domain.WorkflowDefinition workflow, int? basedOn, int? restoredFrom, CancellationToken cancellationToken)
    {
        workflow.Revision = basedOn ?? workflow.Revision;
        return await store.UpdateAsync(workflow, this.User.Identity?.Name, restoredFrom, cancellationToken)
            ? this.Ok(this.ToDetail(workflow, loader))
            : this.Conflict(new ValidationProblemDto(
                ["Someone else saved this workflow in the meantime. Nothing is overwritten: copy your change, reload the page and see the history."]));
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

    private static List<string> SpecValidationErrors(WorkflowSpec spec)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(spec.Id))
        {
            errors.Add("Workflow id is required.");
        }

        if (string.IsNullOrWhiteSpace(spec.Title))
        {
            errors.Add("Title is required.");
        }

        if (spec.Nodes.Count == 0)
        {
            errors.Add("At least one node must be defined.");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in spec.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id) || !ids.Add(node.Id))
            {
                errors.Add($"Node id '{node.Id}' is empty or duplicated; node ids must be unique.");
                continue;
            }

            if (node.Branches is not null)
            {
                if (node.Branches.Count < 2)
                {
                    errors.Add($"Parallel fork '{node.Id}' needs at least two branches.");
                }

                foreach (var branch in node.Branches)
                {
                    foreach (var member in branch)
                    {
                        if (string.IsNullOrWhiteSpace(member.Id) || !ids.Add(member.Id))
                        {
                            errors.Add($"Branch node id '{member.Id}' of fork '{node.Id}' is empty or duplicated; node ids must be unique.");
                            continue;
                        }

                        if (string.IsNullOrWhiteSpace(member.AgentName) || string.IsNullOrWhiteSpace(member.Role)
                            || string.IsNullOrWhiteSpace(member.Harness))
                        {
                            errors.Add($"Branch node '{member.Id}' of fork '{node.Id}' needs agent name, role and harness.");
                        }
                    }
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(node.AgentName) || string.IsNullOrWhiteSpace(node.Role)
                || string.IsNullOrWhiteSpace(node.Harness))
            {
                errors.Add($"Node '{node.Id}' needs agent name, role and harness.");
            }

            if (node.Question is not null && string.IsNullOrWhiteSpace(node.Question.Prompt))
            {
                // Choices are optional (free-text question, ADR 0024); the
                // prompt is what the user is asked.
                errors.Add($"Node '{node.Id}' has a question but no prompt.");
            }
        }

        return errors;
    }
}
