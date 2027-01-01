namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.Users;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Stages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Stages of a project (ADR 0043). Everybody sees them; only an administrator
/// changes them, because they hold commands and the rules for production.
/// </summary>
[ApiController]
[Route("api/projects/{projectId:guid}/stages")]
[Produces("application/json")]
public sealed class StagesController(IStageStore stages, IStageAccess access, IProjectStore projects, IUserStore users, Connections connections) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid projectId, CancellationToken cancellationToken)
    {
        if (await projects.GetAsync(projectId, cancellationToken) is null)
        {
            return this.NotFound();
        }

        return this.Ok(new StagesResponse(
            [.. (await stages.ListAsync(projectId, cancellationToken)).Select(ToDto)],
            [.. (await stages.ListRecordsAsync(projectId, cancellationToken)).Take(50).Select(r => new StageRecordDto(
                r.StageId, r.RunId, r.TaskId, r.TaskTitle, r.Action.ToString(), r.Commit, r.Succeeded, r.Details, r.ApprovedBy, r.At))],
            [.. (await users.ListAsync(cancellationToken)).Where(u => !u.IsDisabled).Select(u => new PersonDto(u.Id, $"{u.DisplayName} ({u.UserName})"))],
            this.User.IsInRole(SessionAuthenticationHandler.AdminRole)));
    }

    /// <summary>Asks the stage itself whether it answers and what runs there.</summary>
    [HttpGet("{stageId:guid}/state")]
    public async Task<IActionResult> State(Guid projectId, Guid stageId, CancellationToken cancellationToken)
    {
        if ((await stages.ListAsync(projectId, cancellationToken)).FirstOrDefault(s => s.Id == stageId) is not { } stage)
        {
            return this.NotFound();
        }

        var state = await access.LookAsync(stage, cancellationToken);
        return this.Ok(new StageStateDto(state.IsHealthy, state.Version, state.Details));
    }

    [HttpPost]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Add(Guid projectId, [FromBody] StageDto request, CancellationToken cancellationToken)
    {
        if (await projects.GetAsync(projectId, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var (stage, errors) = await this.ReadAsync(projectId, Guid.NewGuid(), request, cancellationToken);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        await stages.AddAsync(stage, cancellationToken);
        await connections.AdoptAsync(cancellationToken);
        return this.Ok(ToDto(stage));
    }

    [HttpPut("{stageId:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Update(Guid projectId, Guid stageId, [FromBody] StageDto request, CancellationToken cancellationToken)
    {
        var (stage, errors) = await this.ReadAsync(projectId, stageId, request, cancellationToken);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        if (!await stages.UpdateAsync(stage, cancellationToken))
        {
            return this.NotFound();
        }

        await connections.AdoptAsync(cancellationToken);
        return this.Ok(ToDto(stage));
    }

    [HttpDelete("{stageId:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Delete(Guid projectId, Guid stageId, CancellationToken cancellationToken) =>
        await stages.DeleteAsync(projectId, stageId, cancellationToken) ? this.NoContent() : this.NotFound();

    private async Task<(ProjectStage Stage, List<string> Errors)> ReadAsync(Guid projectId, Guid id, StageDto request, CancellationToken cancellationToken)
    {
        static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var errors = new List<string>();
        if (!Enum.TryParse<StageKind>(request.Kind, true, out var kind) || !Enum.IsDefined(kind))
        {
            errors.Add("Kind is Test or Production.");
        }

        if (!Enum.TryParse<StageReach>(request.ReachedBy, true, out var reach) || !Enum.IsDefined(reach))
        {
            errors.Add($"ReachedBy is one of: {string.Join(", ", Enum.GetNames<StageReach>())}.");
        }

        var stage = new ProjectStage
        {
            Id = id,
            ProjectId = projectId,
            Name = Text(request.Name) ?? string.Empty,
            Order = request.Order,
            Kind = kind,
            ReachedBy = reach,
            Target = Text(request.Target),
            DeployCommand = Text(request.DeployCommand),
            RollbackCommand = Text(request.RollbackCommand),
            CredentialEnvVar = Text(request.CredentialEnvVar),
            Address = Text(request.Address),
            HealthAddress = Text(request.HealthAddress),
            VersionAddress = Text(request.VersionAddress),
            NeedsApproval = request.NeedsApproval,
            ApproverIds = [.. (request.ApproverIds ?? []).Distinct()],
            NeedsPreviousStage = request.NeedsPreviousStage,
        };
        ConnectionKind? server = Enum.TryParse<ConnectionKind>(reach.ToString(), out var parsed) ? parsed : null;
        if (await connections.ChooseAsync(projectId, request.ConnectionId, server, null, null, true, errors, cancellationToken) is { } connection)
        {
            (stage.ConnectionId, stage.Target, stage.CredentialEnvVar) = (connection.Id, connection.Address, connection.CredentialEnvVar);
        }

        if (stage.Name.Length is 0 or > 100)
        {
            errors.Add("A stage needs a name of at most 100 characters.");
        }

        if ((await stages.ListAsync(projectId, cancellationToken)).Any(s => s.Id != id && string.Equals(s.Name, stage.Name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"There is a stage '{stage.Name}' already.");
        }

        if (reach != StageReach.Address && stage.Target is null)
        {
            // GitLab has one pipeline per repository; its name does not matter, but says what is meant.
            errors.Add("Say how the stage is reached: pipeline, user@host, docker host or kubernetes context.");
        }

        if (reach is StageReach.Ssh or StageReach.Docker or StageReach.Kubernetes && stage.DeployCommand is null)
        {
            errors.Add("A stage reached by ssh, docker or kubernetes needs a deploy command.");
        }

        if (reach == StageReach.Ssh && stage.Target is not null && !LocalStageCommands.SshTarget.IsMatch(stage.Target))
        {
            errors.Add("The target of ssh is user@host.");
        }

        if (stage.CredentialEnvVar is not null && !LocalStageCommands.VariableName.IsMatch(stage.CredentialEnvVar))
        {
            errors.Add("Give the NAME of an environment variable, never the credential itself.");
        }

        foreach (var address in new[] { stage.Address, stage.HealthAddress, stage.VersionAddress }.OfType<string>())
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            {
                errors.Add($"'{address}' is not an http or https address.");
            }
        }

        return (stage, errors);
    }

    private static StageDto ToDto(ProjectStage s) => new(
        s.Id, s.Name, s.Order, s.Kind.ToString(), s.ReachedBy.ToString(), s.Target, s.DeployCommand, s.RollbackCommand, s.CredentialEnvVar,
        s.Address, s.HealthAddress, s.VersionAddress, s.NeedsApproval, s.ApproverIds, s.NeedsPreviousStage, s.ConnectionId);
}
