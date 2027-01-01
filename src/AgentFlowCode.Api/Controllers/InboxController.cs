namespace AgentFlowCode.Api.Controllers;

using System.Security.Cryptography;
using System.Text;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Takes tickets from systems without a connector of their own (ADR 0057). The
/// sender shows the token of the connection; nobody is signed in here.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/projects/{id:guid}/backlogs/{backlogId:guid}/inbox")]
public sealed class InboxController(IProjectStore store, IBacklogItemStore items, BacklogTaskAutomation automation, ILogger<InboxController> logger) : ControllerBase
{
    private const int MaxLabels = 50;

    /// <summary>Adds a ticket, or changes the one with this id.</summary>
    [HttpPost]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> Take(Guid id, Guid backlogId, [FromBody] InboxTicket ticket, CancellationToken cancellationToken)
    {
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        var expected = backlog is { SourceType: BacklogSourceType.Webhook } ? TrackerToken.Of(backlog) : null;
        var header = this.Request.Headers.Authorization.ToString();
        var given = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : string.Empty;
        if (expected is null || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected))))
        {
            return this.Unauthorized(); // The same whether the backlog exists or not.
        }

        var errors = new List<string>();
        var key = ticket.Id?.Trim() ?? string.Empty;
        if (key.Length is 0 or > 200)
        {
            errors.Add("id is required, at most 200 characters.");
        }

        var state = BacklogItemState.Open;
        if (ticket.State is not null && (!Enum.TryParse(ticket.State, ignoreCase: true, out state) || !Enum.IsDefined(state) || char.IsDigit(ticket.State[0])))
        {
            errors.Add("state is one of: open, inProgress, done, closed.");
        }

        if (ticket.Labels?.Count > MaxLabels || ticket.Labels?.Any(l => string.IsNullOrWhiteSpace(l) || l.Length > 100) == true || ticket.Type?.Length > 100)
        {
            errors.Add($"At most {MaxLabels} labels; a label and the type have at most 100 characters.");
        }

        var known = errors.Count == 0 ? await items.FindAsync(backlogId, key, cancellationToken) : null;
        if (known is null && string.IsNullOrWhiteSpace(ticket.Title))
        {
            errors.Add("title is required for a new ticket.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        // What is not said stays as it is.
        var item = new BacklogItem
        {
            BacklogId = backlogId,
            ExternalId = key,
            Title = string.IsNullOrWhiteSpace(ticket.Title) ? known!.Title : ticket.Title.Trim(),
            Description = ticket.Description ?? known?.Description,
            ItemTypeName = string.IsNullOrWhiteSpace(ticket.Type) ? known?.ItemTypeName ?? "Task" : ticket.Type.Trim(),
            Labels = ticket.Labels?.Select(l => l.Trim()).Distinct().ToList() ?? known?.Labels ?? [],
            State = ticket.State is null ? known?.State ?? BacklogItemState.Open : state,
        };
        var project = (await store.GetAsync(id, cancellationToken))!;
        var outcome = (await automation.SyncAsync(project, backlog!, new BacklogItemsResult(true, "connected", [item]), cancellationToken)).Single();
        logger.LogInformation("Took ticket {ItemId} into backlog {BacklogId}", outcome.Item.Id, backlogId);
        return this.Ok(new InboxAnswer(key, known is null, outcome.TaskId));
    }
}
