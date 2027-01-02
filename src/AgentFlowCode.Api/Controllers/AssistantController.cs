namespace AgentFlowCode.Api.Controllers;

using System.Security.Claims;
using System.Security.Cryptography;
using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Assistant;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

/// <summary>The conversation of the signed-in person with the AI (ADR 0052).</summary>
[ApiController]
[Route("api/assistant")]
[Produces("application/json")]
public sealed class AssistantController(ConversationService conversation) : ControllerBase
{
    [HttpGet]
    public Task<ConversationDto> Get(CancellationToken cancellationToken) => conversation.GetAsync(this.UserId, cancellationToken);

    /// <summary>Says something to the AI. The answer comes later; ask with GET.</summary>
    [HttpPost("messages")]
    public async Task<IActionResult> Say([FromBody] SayRequest request, CancellationToken cancellationToken) =>
        await conversation.SayAsync(this.UserId, this.Token, request.Text ?? string.Empty, request.Page, cancellationToken) is { } problem
            ? this.BadRequest(new ValidationProblemDto([problem])) : this.Accepted();

    /// <summary>The yes of the person: now it happens.</summary>
    [HttpPost("suggestions/{id:guid}/accept")]
    public async Task<IActionResult> Accept(Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AcceptRequest? request, CancellationToken cancellationToken) =>
        await conversation.AcceptAsync(this.UserId, id, this.Token, request?.Secret, cancellationToken) switch
        {
            null => this.NoContent(),
            "" => this.Decided(),
            var problem => this.BadRequest(new ValidationProblemDto([problem])),
        };

    [HttpPost("suggestions/{id:guid}/decline")]
    public async Task<IActionResult> Decline(Guid id, CancellationToken cancellationToken) =>
        await conversation.DeclineAsync(this.UserId, id, cancellationToken) ? this.NoContent() : this.Decided();

    /// <summary>Forgets the conversation and stops an answer under way.</summary>
    [HttpDelete]
    public async Task<IActionResult> Clear(CancellationToken cancellationToken)
    {
        await conversation.ClearAsync(this.UserId, cancellationToken);
        return this.NoContent();
    }

    private ConflictObjectResult Decided() => this.Conflict(new ValidationProblemDto(["This was decided already."]));

    private string Token => this.Request.Headers.Authorization.ToString()["Bearer ".Length..].Trim();

    private Guid UserId => Guid.Parse(this.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

/// <summary>Access keys of the signed-in person for programs that speak MCP (ADR 0052).</summary>
[ApiController]
[Route("api/access-keys")]
[Produces("application/json")]
public sealed class AccessKeysController(IAccessKeyStore keys) : ControllerBase
{
    private const int Days = 90;
    private const int Most = 20;

    [HttpGet]
    public async Task<IReadOnlyList<AccessKeyDto>> List(CancellationToken cancellationToken) =>
        [.. (await keys.ListAsync(this.UserId, cancellationToken)).Select(Map)];

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateAccessKeyRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 100 || name.Any(char.IsControl))
        {
            return this.BadRequest(new ValidationProblemDto(["Give the key a name with at most 100 characters, such as the program that uses it."]));
        }

        if ((await keys.ListAsync(this.UserId, cancellationToken)).Count >= Most)
        {
            return this.BadRequest(new ValidationProblemDto([$"You have {Most} keys. Remove one first."]));
        }

        var token = SessionAuthenticationHandler.KeyPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var key = new AccessKey
        {
            UserId = this.UserId, Name = name, TokenHash = SignInService.HashOf(token), MayChange = request.MayChange, ExpiresAt = DateTimeOffset.UtcNow.AddDays(Days),
        };
        await keys.AddAsync(key, cancellationToken);
        return this.Ok(new AccessKeyCreatedDto(Map(key), token));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken) =>
        await keys.RemoveAsync(this.UserId, id, cancellationToken) ? this.NoContent() : this.NotFound();

    private static AccessKeyDto Map(AccessKey key) => new(key.Id, key.Name, key.MayChange, key.CreatedAt, key.ExpiresAt, key.LastUsedAt);

    private Guid UserId => Guid.Parse(this.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
