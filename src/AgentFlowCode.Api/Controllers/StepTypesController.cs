namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Step types people made (ADR 0066). Everybody sees and uses them; changing one means running programs, which is a right of its own.</summary>
[ApiController]
[Route("api/step-types")]
[Produces("application/json")]
public sealed class StepTypesController(IStepTypeStore types, IWorkflowStore workflows, IProjectStore projects, StepTrial trial, ILogger<StepTypesController> logger) : ControllerBase
{
    private const string Writers = SessionAuthenticationHandler.AdminRole + "," + SessionAuthenticationHandler.StepWriterRole;

    [HttpGet]
    public async Task<StepTypesResponse> List(CancellationToken cancellationToken)
    {
        var uses = await this.UsesAsync(cancellationToken);
        return new StepTypesResponse(
            [.. (await types.ListAsync(cancellationToken)).GroupBy(v => v.Key).Select(g => ToDto(g, uses))],
            this.User.IsInRole(SessionAuthenticationHandler.AdminRole) || this.User.IsInRole(SessionAuthenticationHandler.StepWriterRole));
    }

    /// <summary>Saves a type as a new version; the workflows that use an older one stay with it.</summary>
    [HttpPut("{key}")]
    [Authorize(Roles = Writers)]
    public async Task<IActionResult> Save(string key, [FromBody] SaveStepTypeRequest request, CancellationToken cancellationToken)
    {
        StepDefinition type;
        try
        {
            type = StepDefinition.Parse(request.Yaml ?? string.Empty);
        }
        catch (WorkflowParseException e)
        {
            return this.BadRequest(new ValidationProblemDto(e.Errors));
        }

        if (type.Id != key)
        {
            return this.BadRequest(new ValidationProblemDto([$"The id in the file is '{type.Id}', not '{key}'. A type keeps its id: workflows name it."]));
        }

        if (request.ProjectId is { } projectId && await projects.GetAsync(projectId, cancellationToken) is null)
        {
            return this.BadRequest(new ValidationProblemDto(["There is no such project."]));
        }

        var all = await types.ListAsync(cancellationToken);
        var newest = all.FirstOrDefault(v => v.Key == key);
        if ((newest?.Number ?? 0) != request.BasedOn)
        {
            return this.Conflict(new ValidationProblemDto([request.BasedOn == 0
                ? $"There is a step type '{key}' already."
                : $"Somebody else saved version {newest?.Number ?? 0} in the meantime. Nothing is overwritten: copy your change and reload the page."]));
        }

        if (request.ProjectId is not null && request.ProjectId != newest?.ProjectId
            && (await this.UsesAsync(cancellationToken)).Where(u => u.Key == key && u.ProjectId != request.ProjectId).Select(u => u.Use.Workflow).Distinct().ToList() is { Count: > 0 } others)
        {
            return this.BadRequest(new ValidationProblemDto([$"These workflows outside the project use it: {string.Join(", ", others)}."]));
        }

        // Written anew, so that what is stored is what was checked.
        var version = new StepTypeVersion { Key = key, Number = request.BasedOn + 1, ProjectId = request.ProjectId, Yaml = type.ToYaml(), CreatedBy = this.User.Identity?.Name };
        if (!await types.AddAsync(version, cancellationToken))
        {
            return this.Conflict(new ValidationProblemDto(["Somebody else saved it at the same moment. Reload the page."]));
        }

        logger.LogInformation("Step type {Key} saved as version {Version}", key, version.Number);
        return this.Ok(ToDto([version, .. all.Where(v => v.Key == key)], await this.UsesAsync(cancellationToken)));
    }

    [HttpDelete("{key}")]
    [Authorize(Roles = Writers)]
    public async Task<IActionResult> Delete(string key, CancellationToken cancellationToken)
    {
        if ((await types.ListAsync(cancellationToken)).All(v => v.Key != key))
        {
            return this.NotFound();
        }

        if ((await this.UsesAsync(cancellationToken)).Where(u => u.Key == key).Select(u => u.Use.Workflow).Distinct().ToList() is { Count: > 0 } names)
        {
            return this.Conflict(new ValidationProblemDto([$"These workflows use it: {string.Join(", ", names)}."]));
        }

        await types.DeleteAsync(key, cancellationToken);
        return this.NoContent();
    }

    /// <summary>Runs it once, saved or not, in a copy of a repository that is thrown away.</summary>
    [HttpPost("try")]
    [Authorize(Roles = Writers)]
    public async Task<IActionResult> Try([FromBody] TryStepTypeRequest request, CancellationToken cancellationToken)
    {
        if (await projects.GetRepositoryAsync(request.ProjectId, request.RepositoryId, cancellationToken) is not { } repository)
        {
            return this.NotFound();
        }

        try
        {
            var type = StepDefinition.Parse(request.Yaml ?? string.Empty);
            if (type.IsAgent)
            {
                return this.BadRequest(new ValidationProblemDto(["An agent does this step. Try it in a workflow."]));
            }

            var with = request.With ?? [];
            if (type.ProblemsOf(with).ToList() is { Count: > 0 } problems)
            {
                return this.BadRequest(new ValidationProblemDto(problems));
            }

            var result = await trial.RunAsync(type, with, RunRepository.Of(Guid.NewGuid(), repository), cancellationToken);
            return this.Ok(new StepTrialDto(result.Passed, result.Output, result.Results, result.Changes));
        }
        catch (WorkflowParseException e)
        {
            return this.BadRequest(new ValidationProblemDto(e.Errors));
        }
        catch (InvalidOperationException e)
        {
            return this.BadRequest(new ValidationProblemDto([e.Message]));
        }
    }

    private async Task<List<(string Key, Guid? ProjectId, StepTypeUseDto Use)>> UsesAsync(CancellationToken cancellationToken)
    {
        var found = new List<(string, Guid?, StepTypeUseDto)>();
        foreach (var workflow in (await workflows.ListAsync(cancellationToken)).Where(w => w.Yaml.Contains("uses:", StringComparison.Ordinal)))
        {
            try
            {
                found.AddRange(OwnStepTypes.StepsOf(new WorkflowYamlParser().Parse(workflow.Yaml)).Select(s => StepUse.Parse(s.System!.Uses)!).Distinct()
                    .Select(u => (u.Key, workflow.ProjectId, new StepTypeUseDto(workflow.Id, workflow.Name, u.Version))));
            }
            catch (WorkflowParseException)
            {
                // It cannot run, so it uses nothing.
            }
        }

        return found;
    }

    private static StepTypeDto ToDto(IEnumerable<StepTypeVersion> versions, List<(string Key, Guid? ProjectId, StepTypeUseDto Use)> uses)
    {
        var all = versions.ToList();
        return new StepTypeDto(all[0].Key, all[0].ProjectId, [.. all.Select(v => new StepTypeVersionDto(v.Number, v.Yaml, v.CreatedAt, v.CreatedBy))], [.. uses.Where(u => u.Key == all[0].Key).Select(u => u.Use)]);
    }
}
