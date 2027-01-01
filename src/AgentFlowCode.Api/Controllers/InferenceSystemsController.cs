namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Stores;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Inference-system registry endpoints: CRUD for the LLM endpoints workflow
/// agent nodes bind to by name (ADR 0011). Credentials are stored by env
/// reference only — the NAME of the environment variable, never a value
/// (ADR 0012).
/// </summary>
[ApiController]
[Route("api/inference-systems")]
[Produces("application/json")]
public sealed class InferenceSystemsController(
    IInferenceSystemStore store,
    ILogger<InferenceSystemsController> logger) : ControllerBase
{
    private static readonly HashSet<string> KnownTypes = new(StringComparer.Ordinal) { "openai-compatible" };

    /// <summary>List all registered inference systems.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<InferenceSystemDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var systems = await store.ListAsync(cancellationToken);
        return this.Ok(systems.Select(CatalogMapper.ToDto).ToList());
    }

    /// <summary>Get an inference system.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(InferenceSystemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var system = await store.GetAsync(id, cancellationToken);
        return system is null ? this.NotFound() : this.Ok(CatalogMapper.ToDto(system));
    }

    /// <summary>Register an inference system.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(InferenceSystemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] SaveInferenceSystemRequest request, CancellationToken cancellationToken)
    {
        var errors = ValidationErrors(request);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        if (await store.GetByNameAsync(request.Name.Trim(), cancellationToken) is not null)
        {
            return this.Conflict(new ValidationProblemDto(
                [$"An inference system named '{request.Name.Trim()}' already exists; names must be unique."]));
        }

        var system = ToDomain(new Domain.InferenceSystem(), request);
        await store.AddAsync(system, cancellationToken);
        if (system.IsDefault)
        {
            await store.ClearDefaultExceptAsync(system.Id, cancellationToken);
        }

        logger.LogInformation("Registered inference system {InferenceSystemId} ({Name})", system.Id, system.Name);
        return this.CreatedAtAction(nameof(this.Get), new { id = system.Id }, CatalogMapper.ToDto(system));
    }

    /// <summary>Update an inference system.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(InferenceSystemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        Guid id, [FromBody] SaveInferenceSystemRequest request, CancellationToken cancellationToken)
    {
        var system = await store.GetAsync(id, cancellationToken);
        if (system is null)
        {
            return this.NotFound();
        }

        var errors = ValidationErrors(request);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var nameOwner = await store.GetByNameAsync(request.Name.Trim(), cancellationToken);
        if (nameOwner is not null && nameOwner.Id != id)
        {
            return this.Conflict(new ValidationProblemDto(
                [$"An inference system named '{request.Name.Trim()}' already exists; names must be unique."]));
        }

        ToDomain(system, request);
        await store.UpdateAsync(system, cancellationToken);
        if (system.IsDefault)
        {
            await store.ClearDefaultExceptAsync(system.Id, cancellationToken);
        }

        return this.Ok(CatalogMapper.ToDto(system));
    }

    /// <summary>Remove an inference system from the registry.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        return await store.DeleteAsync(id, cancellationToken) ? this.NoContent() : this.NotFound();
    }

    private static Domain.InferenceSystem ToDomain(Domain.InferenceSystem system, SaveInferenceSystemRequest request)
    {
        system.Name = request.Name.Trim();
        system.Type = request.Type.Trim();
        system.BaseUrl = request.BaseUrl.Trim();
        system.DefaultModel = request.DefaultModel.Trim();
        system.Models = [.. (request.Models ?? []).Where(m => !string.IsNullOrWhiteSpace(m))];
        system.ApiKeyEnvVar = string.IsNullOrWhiteSpace(request.ApiKeyEnvVar) ? null : request.ApiKeyEnvVar.Trim();
        system.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        system.IsDefault = request.IsDefault;
        return system;
    }

    private static List<string> ValidationErrors(SaveInferenceSystemRequest request)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Type))
        {
            errors.Add("Type is required.");
        }
        else if (!KnownTypes.Contains(request.Type.Trim()))
        {
            errors.Add($"Type '{request.Type.Trim()}' is not supported; known types: {string.Join(", ", KnownTypes)}.");
        }

        if (string.IsNullOrWhiteSpace(request.BaseUrl) || !Uri.TryCreate(request.BaseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            errors.Add("BaseUrl must be an absolute http(s) URL.");
        }

        if (string.IsNullOrWhiteSpace(request.DefaultModel))
        {
            errors.Add("DefaultModel is required.");
        }

        return errors;
    }
}
