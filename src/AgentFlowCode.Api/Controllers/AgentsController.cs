namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using Microsoft.AspNetCore.Mvc;

/// <summary>What the server is set up with: the coding agents and the channels to people.</summary>
[ApiController]
[Produces("application/json")]
public sealed class AgentsController(ICodingAgents agents, INotifier notifier) : ControllerBase
{
    /// <summary>Which coding agents can work and how they are signed in. Never a key.</summary>
    [HttpGet("api/agents")]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        this.Ok((await agents.SignInsAsync(cancellationToken)).Select(a => new AgentSignInDto(a.Harness, a.Problem, a.By)).ToList());

    /// <summary>Names of the channels a notify step can use.</summary>
    [HttpGet("api/notification-channels")]
    public IActionResult Channels() => this.Ok(notifier.Channels);
}
