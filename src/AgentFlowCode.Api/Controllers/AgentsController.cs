namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>What the server is set up with: the coding agents and the channels to people.</summary>
[ApiController]
[Produces("application/json")]
public sealed class AgentsController(ICodingAgents agents, IAgentAccessStore access, IInferenceSystemStore endpoints, INotifier notifier, IAgentLogins logins, AgentHosts hosts) : ControllerBase
{
    /// <summary>Which coding agents can work and how they reach a model. Never a key.</summary>
    [HttpGet("api/agents")]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        this.Ok((await agents.SignInsAsync(cancellationToken)).Select(a => new AgentSignInDto(
            a.Harness, a.Problem, a.By, a.Ways, a.Access?.By switch { null => null, AccessBy.ApiKey => "apiKey", AccessBy.Endpoint => "endpoint", _ => "subscription" },
            a.Endpoint?.Id, a.Endpoint?.Name, a.Endpoint?.BaseUrl, a.Access?.Model ?? a.Endpoint?.DefaultModel,
            hosts.IsManaged && a.Problem?.StartsWith(LocalAgentProcesses.ProxyRefuses, StringComparison.Ordinal) == true ? a.Endpoint?.BaseUrl : null)).ToList());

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

    /// <summary>Starts the sign-in of a program where it runs, and shows what it says (ADR 0072).</summary>
    [HttpPost("api/agents/{harness}/sign-in")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> SignIn(string harness, CancellationToken cancellationToken) => this.Seen(
        IAgentLogins.Guided.Contains(harness) ? await logins.StartAsync(harness, cancellationToken) : null, "This sign-in needs a terminal on the server.");

    [HttpGet("api/agents/{harness}/sign-in")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> LookAtSignIn(string harness, CancellationToken cancellationToken) => this.Seen(
        IAgentLogins.Guided.Contains(harness) ? await logins.ReadAsync(harness, cancellationToken) : null, "Nobody signs in there now.");

    /// <summary>A line for the program, such as the code from the browser. It is neither kept nor logged.</summary>
    [HttpPost("api/agents/{harness}/sign-in/input")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> AnswerSignIn(string harness, [FromBody] AgentLoginInput request, CancellationToken cancellationToken)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        if (!IAgentLogins.Guided.Contains(harness) || text.Length > 4000 || text.Any(char.IsControl))
        {
            return this.BadRequest(new ValidationProblemDto(["One line, at most 4000 characters."]));
        }

        await logins.WriteAsync(harness, text, cancellationToken);
        return this.NoContent();
    }

    [HttpDelete("api/agents/{harness}/sign-in")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> StopSignIn(string harness, CancellationToken cancellationToken)
    {
        if (IAgentLogins.Guided.Contains(harness))
        {
            await logins.StopAsync(harness, cancellationToken);
        }

        return this.NoContent();
    }

    /// <summary>Addresses the agents may reach because an administrator said so.</summary>
    [HttpGet("api/agent-hosts")]
    public IActionResult Hosts() => this.Ok(new AgentHostsDto(hosts.IsManaged, [.. hosts.List().Select(h => $"{h.Scheme}://{h.Host}:{h.Port}")]));

    [HttpPost("api/agent-hosts")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public IActionResult AllowHost([FromBody] AgentHostRequest request) => this.Change(request.Address, hosts.Allow);

    [HttpDelete("api/agent-hosts")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public IActionResult RemoveHost([FromQuery] string? address) => this.Change(address, hosts.Remove);

    private IActionResult Change(string? address, Action<AgentHost> change)
    {
        var problem = !hosts.IsManaged ? "The network of the agents is not set up by this server."
            : AgentHost.Of(address) is null ? "Enter an address with http or https and a host name. This machine itself is never allowed." : null;
        if (problem is not null)
        {
            return this.BadRequest(new ValidationProblemDto([problem]));
        }

        change(AgentHost.Of(address)!);
        return this.NoContent();
    }

    private IActionResult Seen(AgentLogin? login, string why) =>
        login is null ? this.NotFound(new ValidationProblemDto([why])) : this.Ok(new AgentLoginDto(login.IsRunning, login.Text, login.Links));

    /// <summary>Names of the channels a notify step can use.</summary>
    [HttpGet("api/notification-channels")]
    public async Task<IActionResult> Channels(CancellationToken cancellationToken) => this.Ok(await notifier.ListAsync(cancellationToken));
}
