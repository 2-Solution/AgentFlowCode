namespace AgentFlowCode.Api.Controllers;

using System.Diagnostics;
using System.Text.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Stores;
using Microsoft.AspNetCore.Authorization;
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
    IHttpClientFactory clients,
    ILogger<InferenceSystemsController> logger) : ControllerBase
{
    private static readonly HashSet<string> KnownTypes = new(StringComparer.Ordinal) { "openai-compatible" };

    /// <summary>List all registered inference servers.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<InferenceSystemDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var systems = await store.ListAsync(cancellationToken);
        return this.Ok(systems.Select(CatalogMapper.ToDto).ToList());
    }

    /// <summary>Get an inference server.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(InferenceSystemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var system = await store.GetAsync(id, cancellationToken);
        return system is null ? this.NotFound() : this.Ok(CatalogMapper.ToDto(system));
    }

    /// <summary>Asks the endpoint for its models: does it answer, how fast, with what.</summary>
    [HttpGet("{id:guid}/state")]
    public async Task<IActionResult> State(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } system)
        {
            return this.NotFound();
        }

        var key = system.ApiKeyEnvVar is null ? null : Environment.GetEnvironmentVariable(system.ApiKeyEnvVar);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var watch = Stopwatch.StartNew();
        try
        {
            using var http = clients.CreateClient("Inference");
            http.MaxResponseContentBufferSize = 1_000_000;
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{system.BaseUrl.TrimEnd('/')}/models");
            if (!string.IsNullOrEmpty(key))
            {
                request.Headers.Authorization = new("Bearer", key);
            }

            var interfaces = Task.WhenAll(Interfaces.Select(i => OffersAsync(http, system, key, i.Path, timeout.Token)));
            using var answer = await http.SendAsync(request, timeout.Token);
            var milliseconds = (int)watch.ElapsedMilliseconds;
            return this.Ok(new InferenceStateDto(true, milliseconds, answer.IsSuccessStatusCode ? ModelsIn(await answer.Content.ReadAsStringAsync(timeout.Token)) : [], (int)answer.StatusCode switch
            {
                >= 200 and < 300 or 404 => null, // Some servers have no list of models.
                401 or 403 when system.ApiKeyEnvVar is null => "It wants a key, and no variable is named for it.",
                401 or 403 when string.IsNullOrEmpty(key) => $"It wants a key, and {system.ApiKeyEnvVar} is not set in the API.",
                401 or 403 => $"It refuses the key in {system.ApiKeyEnvVar}.",
                var code => $"It answers with HTTP {code}.",
            }, [.. Interfaces.Zip(await interfaces).Where(i => i.Second).Select(i => i.First.Key)]));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return this.Ok(new InferenceStateDto(false, (int)watch.ElapsedMilliseconds, [], e is OperationCanceledException ? "No answer within 5 s." : "The API does not reach it."));
        }
    }

    private static readonly (string Key, string Path)[] Interfaces =
        [("chat", "/v1/chat/completions"), ("responses", "/v1/responses"), ("messages", "/v1/messages"), ("gemini", "/v1beta/models/x:generateContent")];

    /// <summary>
    /// Sends a body that no server can read: where the address exists it says
    /// so without starting a model, elsewhere comes 404.
    /// </summary>
    private static async Task<bool> OffersAsync(HttpClient http, Domain.InferenceSystem system, string? key, string path, CancellationToken cancellationToken)
    {
        var root = system.BaseUrl.TrimEnd('/');
        root = root.EndsWith("/v1", StringComparison.Ordinal) ? root[..^3] : root;
        using var request = new HttpRequestMessage(HttpMethod.Post, root + path) { Content = new StringContent("{", System.Text.Encoding.UTF8, "application/json") };
        if (!string.IsNullOrEmpty(key))
        {
            request.Headers.Authorization = new("Bearer", key);
        }

        try
        {
            using var answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return (int)answer.StatusCode is 400 or 415 or 422 or 500;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    private static List<string> ModelsIn(string answer)
    {
        try
        {
            using var json = JsonDocument.Parse(answer);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                ? [.. data.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                    .Select(m => m.GetProperty("id").GetString()!).Order(StringComparer.Ordinal).Take(200)]
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Register an inference server.</summary>
    [HttpPost]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)] // The variable named for the key can hold the credential of something else (issue #107).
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
                [$"An inference server named '{request.Name.Trim()}' already exists; names must be unique."]));
        }

        var system = ToDomain(new Domain.InferenceSystem(), request);
        await store.AddAsync(system, cancellationToken);
        if (system.IsDefault)
        {
            await store.ClearDefaultExceptAsync(system.Id, cancellationToken);
        }

        logger.LogInformation("Registered inference server {InferenceSystemId} ({Name})", system.Id, system.Name);
        return this.CreatedAtAction(nameof(this.Get), new { id = system.Id }, CatalogMapper.ToDto(system));
    }

    /// <summary>Update an inference server.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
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
                [$"An inference server named '{request.Name.Trim()}' already exists; names must be unique."]));
        }

        ToDomain(system, request);
        await store.UpdateAsync(system, cancellationToken);
        if (system.IsDefault)
        {
            await store.ClearDefaultExceptAsync(system.Id, cancellationToken);
        }

        return this.Ok(CatalogMapper.ToDto(system));
    }

    /// <summary>Remove an inference server from the registry.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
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
