namespace AgentFlowCode.Api.Controllers;

using System.Security.Claims;
using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Hints;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

/// <summary>What the AI says by itself, and the rules of the signed-in person for it (ADR 0069).</summary>
[ApiController]
[Route("api/help")]
[Produces("application/json")]
public sealed class HelpController(HintService hints, IHelpStore store) : ControllerBase
{
    [HttpGet("hints")]
    public Task<HintsResponse> Hints(CancellationToken cancellationToken) =>
        hints.ListAsync(this.UserId, this.User.IsInRole(SessionAuthenticationHandler.AdminRole), this.Request.Headers.Authorization.ToString()["Bearer ".Length..].Trim(), cancellationToken);

    [HttpPost("hints/{id:guid}/accept")]
    public async Task<IActionResult> Accept(Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AcceptRequest? request, CancellationToken cancellationToken) =>
        await hints.AcceptAsync(this.UserId, id, this.Request.Headers.Authorization.ToString()["Bearer ".Length..].Trim(), request?.Secret, cancellationToken) switch
        {
            null => this.NoContent(),
            "" => this.Conflict(new ValidationProblemDto(["This was decided already."])),
            var problem => this.BadRequest(new ValidationProblemDto([problem])),
        };

    [HttpPost("hints/{id:guid}/decline")]
    public async Task<IActionResult> Decline(Guid id, CancellationToken cancellationToken) =>
        await hints.DeclineAsync(this.UserId, id, cancellationToken) ? this.NoContent() : this.Conflict(new ValidationProblemDto(["This was decided already."]));

    [HttpGet]
    public Task<HelpDto> Get(CancellationToken cancellationToken) => hints.GetHelpAsync(this.UserId, cancellationToken);

    /// <summary>Whether the AI may speak up by itself.</summary>
    [HttpPut]
    public async Task<IActionResult> Save([FromBody] SaveHelpRequest request, CancellationToken cancellationToken)
    {
        _ = await store.ListRulesAsync(this.UserId, cancellationToken);
        var look = await store.GetLookAsync(this.UserId, cancellationToken);
        look.IsOn = request.IsOn;
        await store.SaveLookAsync(look, cancellationToken);
        return this.NoContent();
    }

    [HttpGet("rules")]
    public async Task<IReadOnlyList<HelpRuleDto>> Rules(CancellationToken cancellationToken) => (await hints.GetHelpAsync(this.UserId, cancellationToken)).Rules;

    [HttpPost("rules")]
    public async Task<IActionResult> Add([FromBody] SaveHelpRuleRequest request, CancellationToken cancellationToken)
    {
        var rules = await store.ListRulesAsync(this.UserId, cancellationToken);
        var text = request.Text?.Trim() ?? string.Empty;
        var problem = Problem(text) ?? (rules.Count >= HelpRules.Most ? $"At most {HelpRules.Most} rules. Remove one first." : null);
        if (problem is not null)
        {
            return this.BadRequest(new ValidationProblemDto([problem]));
        }

        var rule = new HelpRule { UserId = this.UserId, Text = text, IsOn = request.IsOn ?? true, Order = rules.Select(r => r.Order).DefaultIfEmpty(-1).Max() + 1 };
        rule.Key = rule.Id.ToString("N");
        await store.SaveRuleAsync(rule, cancellationToken);
        return this.Ok(new HelpRuleDto(rule.Id, rule.Text, null, rule.IsOn, 0, 0));
    }

    /// <summary>Changes a rule. The sentence before stays, to take it back.</summary>
    [HttpPut("rules/{id:guid}")]
    public async Task<IActionResult> Change(Guid id, [FromBody] SaveHelpRuleRequest request, CancellationToken cancellationToken)
    {
        if ((await store.ListRulesAsync(this.UserId, cancellationToken)).FirstOrDefault(r => r.Id == id) is not { } rule)
        {
            return this.NotFound();
        }

        var text = request.Text?.Trim() ?? rule.Text;
        if (Problem(text) is { } problem)
        {
            return this.BadRequest(new ValidationProblemDto([problem]));
        }

        (rule.Before, rule.Text, rule.IsOn) = (text == rule.Text ? rule.Before : rule.Text, text, request.IsOn ?? rule.IsOn);
        await store.SaveRuleAsync(rule, cancellationToken);
        return this.NoContent();
    }

    [HttpDelete("rules/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await store.DeleteRuleAsync(this.UserId, id, cancellationToken) ? this.NoContent() : this.NotFound();

    private static new string? Problem(string text) =>
        text.Length is 0 or > HelpRules.Longest ? $"Write one sentence, with at most {HelpRules.Longest} characters." : SecretText.IsIn(text) ? SecretText.Refusal : null;

    private Guid UserId => Guid.Parse(this.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

/// <summary>What person and AI both know (ADR 0069).</summary>
[ApiController]
[Route("api/facts")]
[Produces("application/json")]
public sealed class FactsController(IFactStore facts, IProjectStore projects) : ControllerBase
{
    private const int Longest = 500;
    private const int Most = 100;

    /// <summary>Those of a project, or without one those about the person.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<FactDto>> List([FromQuery] Guid? projectId, CancellationToken cancellationToken) =>
        [.. (await facts.ListAsync(projectId is null ? this.UserId : null, projectId, cancellationToken)).Select(f => new FactDto(f.Id, f.ProjectId, f.Text, f.Source, f.SavedBy, f.SavedAt))];

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await this.FindAsync(id, cancellationToken) is { } f ? this.Ok(new FactDto(f.Id, f.ProjectId, f.Text, f.Source, f.SavedBy, f.SavedAt)) : this.NotFound();

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SaveFactRequest request, CancellationToken cancellationToken)
    {
        if (request.ProjectId is { } project && await projects.GetAsync(project, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var owner = request.ProjectId is null ? this.UserId : (Guid?)null;
        return (await facts.ListAsync(owner, request.ProjectId, cancellationToken)).Count >= Most
            ? this.BadRequest(new ValidationProblemDto([$"At most {Most} facts. Remove what is not needed first."]))
            : await this.SaveAsync(new KnownFact { ProjectId = request.ProjectId, UserId = owner }, request, cancellationToken);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Change(Guid id, [FromBody] SaveFactRequest request, CancellationToken cancellationToken) =>
        await this.FindAsync(id, cancellationToken) is { } fact ? await this.SaveAsync(fact, request, cancellationToken) : this.NotFound();

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await this.FindAsync(id, cancellationToken) is not null && await facts.DeleteAsync(id, cancellationToken) ? this.NoContent() : this.NotFound();

    /// <summary>What is about another person does not exist here.</summary>
    private async Task<KnownFact?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await facts.GetAsync(id, cancellationToken) is { } fact && (fact.UserId is null || fact.UserId == this.UserId) ? fact : null;

    private async Task<IActionResult> SaveAsync(KnownFact fact, SaveFactRequest request, CancellationToken cancellationToken)
    {
        var (text, source) = (request.Text?.Trim() ?? string.Empty, request.Source?.Trim() ?? string.Empty);
        var problem = text.Length is 0 or > Longest ? $"Write a short sentence, with at most {Longest} characters." : source.Length > 300 ? "Say in at most 300 characters where it comes from."
            : SecretText.IsIn(text) || SecretText.IsIn(source) ? SecretText.Refusal : null;
        if (problem is not null)
        {
            return this.BadRequest(new ValidationProblemDto([problem]));
        }

        (fact.Text, fact.Source, fact.SavedBy, fact.SavedAt) = (text, source.Length == 0 ? "Written by hand" : source, this.User.Identity?.Name, DateTimeOffset.UtcNow);
        await facts.SaveAsync(fact, cancellationToken);
        return this.Ok(new FactDto(fact.Id, fact.ProjectId, fact.Text, fact.Source, fact.SavedBy, fact.SavedAt));
    }

    private Guid UserId => Guid.Parse(this.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
