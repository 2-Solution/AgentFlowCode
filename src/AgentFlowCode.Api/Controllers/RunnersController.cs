namespace AgentFlowCode.Api.Controllers;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Distribution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>The codes new runners register with. They live in memory: a restart only means to ask for another one.</summary>
public sealed class RunnerCodes
{
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<string, DateTimeOffset> codes = new();

    public RunnerCodeDto Create()
    {
        foreach (var (old, end) in this.codes.Where(c => c.Value < DateTimeOffset.UtcNow))
        {
            this.codes.TryRemove(old, out _);
        }

        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var until = DateTimeOffset.UtcNow + Life;
        this.codes[SignInService.HashOf(code)] = until;
        return new RunnerCodeDto(code, until);
    }

    /// <summary>A code works once.</summary>
    public bool Use(string code) => this.codes.TryRemove(SignInService.HashOf(code), out var until) && until > DateTimeOffset.UtcNow;
}

/// <summary>Runners of their own (ADR 0060): everybody sees them, administrators change them.</summary>
[ApiController]
[Route("api/runners")]
[Produces("application/json")]
public sealed partial class RunnersController(IRunnerStore store, Distributor distributor, RunnerCodes codes) : ControllerBase
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$")]
    private static partial Regex Label { get; }

    [HttpGet]
    public async Task<IReadOnlyList<RunnerDto>> List(CancellationToken cancellationToken) =>
        [.. (await store.ListAsync(cancellationToken)).Select(this.Map)];

    [HttpGet("built-in")]
    public BuiltInRunnerDto BuiltIn() => new(distributor.HasBuiltIn);

    [HttpPost("codes")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public RunnerCodeDto Code() => codes.Create();

    [HttpPut("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Save(Guid id, [FromBody] SaveRunnerRequest request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } runner)
        {
            return this.NotFound();
        }

        if (WhyNot(request.Name, request.Labels) is { } reason)
        {
            return this.BadRequest(new ValidationProblemDto([reason]));
        }

        if ((await store.ListAsync(cancellationToken)).Any(r => r.Id != id && r.Name.Equals(request.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return this.BadRequest(new ValidationProblemDto([$"There is a runner '{request.Name.Trim()}' already."]));
        }

        (runner.Name, runner.Labels, runner.IsPaused) = (request.Name.Trim(), Clean(request.Labels, runner.System), request.IsPaused);
        await store.SaveAsync(runner, cancellationToken);
        distributor.Changed(runner, isGone: false);
        return this.Ok(this.Map(runner));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } runner || !await store.DeleteAsync(id, cancellationToken))
        {
            return this.NotFound();
        }

        distributor.Changed(runner, isGone: true);
        return this.NoContent();
    }

    internal static string? WhyNot(string? name, List<string>? labels) =>
        name?.Trim() is not { Length: > 0 and <= 100 } text || text.Any(char.IsControl) ? "A runner has a name with at most 100 characters."
        : labels?.Count > 20 || labels?.Any(l => !Label.IsMatch(l.Trim())) == true ? "At most 20 labels, each of letters, digits, dot, dash and underscore."
        : null;

    internal static List<string> Clean(List<string>? labels, string system) =>
        [.. (labels ?? []).Select(l => l.Trim().ToLowerInvariant()).Where(l => l != system).Distinct()];

    private RunnerDto Map(Runner runner)
    {
        var state = distributor.StateOf(runner.Id);
        return new RunnerDto(
            runner.Id, runner.Name, runner.System, runner.Version, [.. Distributor.Labels(runner)], runner.IsPaused, state.IsConnected, state.Steps, state.Hello?.Slots ?? 0,
            [.. (state.Hello?.Programs ?? []).Where(p => state.Hello!.SignIns.ContainsKey(p))], runner.CreatedAt, runner.LastSeenAt);
    }
}

/// <summary>What the runners themselves call. They show their key; nobody is signed in here.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/runner")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class RunnerWorkController(IRunnerStore store, Distributor distributor, RunnerCodes codes, ILogger<RunnerWorkController> logger) : ControllerBase
{
    private const string KeyPrefix = "afcr_";

    [HttpPost("register")]
    [RequestSizeLimit(20_000)]
    public async Task<IActionResult> Register(CancellationToken cancellationToken)
    {
        if (await this.ReadAsync<RunnerRegistration>(cancellationToken) is not { Code: not null } request || !codes.Use(request.Code))
        {
            return this.Unauthorized("The code is wrong, used or older than 30 minutes.");
        }

        if (request.System is not ("linux" or "windows") || RunnersController.WhyNot(request.Name, request.Labels) is not null)
        {
            return this.BadRequest(RunnersController.WhyNot(request.Name, request.Labels) ?? "The system is linux or windows.");
        }

        var taken = (await store.ListAsync(cancellationToken)).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = Enumerable.Range(1, int.MaxValue).Select(i => i == 1 ? request.Name.Trim() : $"{request.Name.Trim()} {i}").First(n => !taken.Contains(n));
        var key = KeyPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var runner = new Runner
        {
            Name = name, System = request.System, Labels = RunnersController.Clean(request.Labels, request.System),
            Version = request.Version is { Length: <= 40 } version ? version : string.Empty, KeyHash = SignInService.HashOf(key),
        };
        await store.SaveAsync(runner, cancellationToken);
        logger.LogInformation("Runner {RunnerId} registered", runner.Id);
        return this.Json(new RunnerRegistered(runner.Id, name, key));
    }

    [HttpPost("poll")]
    [RequestSizeLimit(100_000)]
    public async Task<IActionResult> Poll(CancellationToken cancellationToken)
    {
        if (await this.RunnerAsync(cancellationToken) is not { } runner)
        {
            return this.Unauthorized();
        }

        return await this.ReadAsync<RunnerHello>(cancellationToken) is { Active: not null, Programs: not null, SignIns: not null, Slots: > 0 and <= 100, Version.Length: <= 40 } hello
            ? this.Json(await distributor.PollAsync(runner, hello, cancellationToken), RunnerProtocol.BatchType) : this.BadRequest();
    }

    [HttpGet("steps/{step:guid}/code")]
    public async Task<IActionResult> Code(Guid step, [FromQuery] string? have, CancellationToken cancellationToken)
    {
        if (await this.RunnerAsync(cancellationToken) is not { } runner)
        {
            return this.Unauthorized();
        }

        return await distributor.PackAsync(runner.Id, step, have is null ? [] : [have], cancellationToken) is { } file
            ? this.File(new FileStream(file, new FileStreamOptions { Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous }), "application/octet-stream") : this.NotFound();
    }

    [HttpPut("steps/{step:guid}/code")]
    [DisableRequestSizeLimit]
    public async Task<IActionResult> Take(Guid step, CancellationToken cancellationToken) =>
        await this.RunnerAsync(cancellationToken) is not { } runner ? this.Unauthorized()
        : await distributor.TakeAsync(runner.Id, step, this.Request.Body, cancellationToken) ? this.NoContent() : this.NotFound();

    /// <summary>The agent of a step asks its tools (ADR 0067).</summary>
    [HttpPost("steps/{step:guid}/tools")]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> Tools(Guid step, CancellationToken cancellationToken)
    {
        if (await this.RunnerAsync(cancellationToken) is not { } runner)
        {
            return this.Unauthorized();
        }

        if (await this.ReadAsync<System.Text.Json.Nodes.JsonNode>(cancellationToken) is not { } message)
        {
            return this.BadRequest();
        }

        var (found, answer) = await distributor.AskToolsAsync(runner.Id, step, message, cancellationToken);
        return !found ? this.NotFound() : answer is null ? this.NoContent() : this.Json(answer);
    }

    [HttpPost("events")]
    [RequestSizeLimit(200_000_000)]
    public async Task<IActionResult> Event(CancellationToken cancellationToken)
    {
        if (await this.RunnerAsync(cancellationToken) is not { } runner)
        {
            return this.Unauthorized();
        }

        return await this.ReadAsync<CloudEvent>(cancellationToken) is not { Type: RunnerProtocol.StepFinished, Data: not null } message ? this.BadRequest()
            : distributor.Finish(runner.Id, message.Subject, message.Read<StepOutcome>()) ? this.NoContent() : this.NotFound();
    }

    private async Task<Runner?> RunnerAsync(CancellationToken cancellationToken)
    {
        var header = this.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer " + KeyPrefix, StringComparison.Ordinal) ? await store.FindByKeyAsync(SignInService.HashOf(header[7..].Trim()), cancellationToken) : null;
    }

    /// <summary>The protocol has settings of its own, whatever the API uses.</summary>
    private async Task<T?> ReadAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(this.Request.Body, RunnerProtocol.Json, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ContentResult Json<T>(T value, string type = "application/json") => this.Content(JsonSerializer.Serialize(value, RunnerProtocol.Json), type);
}
