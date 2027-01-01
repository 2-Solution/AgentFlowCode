namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>What the server is set up with: the coding agents and the channels to people.</summary>
[ApiController]
[Produces("application/json")]
public sealed class AgentsController(ICodingAgents agents, IAgentAccessStore access, IInferenceSystemStore endpoints, INotifier notifier) : ControllerBase
{
    /// <summary>Which coding agents can work and how they reach a model. Never a key.</summary>
    [HttpGet("api/agents")]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        this.Ok((await agents.SignInsAsync(cancellationToken)).Select(a => new AgentSignInDto(
            a.Harness, a.Problem, a.By, a.Ways, a.Access?.By switch { null => null, AccessBy.ApiKey => "apiKey", AccessBy.Endpoint => "endpoint", _ => "subscription" },
            a.Endpoint?.Id, a.Endpoint?.Name, a.Endpoint?.BaseUrl, a.Access?.Model ?? a.Endpoint?.DefaultModel)).ToList());

    /// <summary>Chooses how an agent reaches its model (ADR 0053).</summary>
    [HttpPut("api/agents/{harness}/access")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Save(string harness, [FromBody] SaveAgentAccessRequest request, CancellationToken cancellationToken)
    {
        var model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim();
        AccessBy? by = request.Access switch { "subscription" => AccessBy.Subscription, "apiKey" => AccessBy.ApiKey, "endpoint" => AccessBy.Endpoint, _ => null };
        var problem =
            !CodingHarness.All.Contains(harness) ? "There is no such coding agent."
            : by is null ? "Access must be subscription, apiKey or endpoint."
            : by == AccessBy.Endpoint && (request.EndpointId is not { } id || await endpoints.GetAsync(id, cancellationToken) is null) ? "Choose one of the endpoints."
            : by != AccessBy.Endpoint && harness == CodingHarness.OpenCode && model?.Trim('/').Contains('/', StringComparison.Ordinal) != true ? "OpenCode needs a model with its provider in front, such as anthropic/claude-sonnet-5-6."
            : model is not null && (model.Length > 200 || model[0] == '-' || model.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) ? "This is not the name of a model."
            : null;
        if (problem is not null)
        {
            return this.BadRequest(new ValidationProblemDto([problem]));
        }

        await access.SaveAsync(
            new AgentAccess { Harness = harness, By = by!.Value, InferenceSystemId = by == AccessBy.Endpoint ? request.EndpointId : null, Model = model }, cancellationToken);
        return this.NoContent();
    }

    /// <summary>Takes the choice back. A sign-in stays where it is.</summary>
    [HttpDelete("api/agents/{harness}/access")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Delete(string harness, CancellationToken cancellationToken) =>
        await access.DeleteAsync(harness, cancellationToken) ? this.NoContent() : this.NotFound();

    /// <summary>Names of the channels a notify step can use.</summary>
    [HttpGet("api/notification-channels")]
    public IActionResult Channels() => this.Ok(notifier.Channels);
}
