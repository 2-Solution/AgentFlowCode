namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Devices;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.Users;
using AgentFlowCode.Application.WorkflowModeling;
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
public sealed class StagesController(IDeviceStore devices, IStageStore stages, IStageTypeStore types, IStageAccess access, IProjectStore projects, IUserStore users, Connections connections, StageReleases releases) : ControllerBase
{
    /// <param name="stageId">Only the releases of this stage.</param>
    /// <param name="onlyReleases">Without checks and tests.</param>
    /// <param name="take">How many records; the answer says how many there are.</param>
    [HttpGet]
    public async Task<IActionResult> List(
        Guid projectId, [FromQuery] Guid? stageId, [FromQuery] bool onlyReleases, [FromQuery] int take = 50, CancellationToken cancellationToken = default)
    {
        if (await projects.GetAsync(projectId, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var known = await types.ListAsync(cancellationToken); // First: it gives a type to a stage without one.
        var all = await stages.ListAsync(projectId, cancellationToken);
        var records = await stages.ListRecordsAsync(projectId, cancellationToken);
        var coming = (await releases.ComingAsync(projectId, all, cancellationToken)).ToLookup(c => c.StageId);
        var found = records.Where(r => (stageId is null || r.StageId == stageId) && (!onlyReleases || r.Action is StageAction.Deploy or StageAction.Rollback)).ToList();
        return this.Ok(new StagesResponse(
            [.. all.Select(s => ToDto(s, known))],
            [.. found.Take(Math.Clamp(take, 1, 500)).Select(ToDto)],
            [.. (await users.ListAsync(cancellationToken)).Where(u => !u.IsDisabled).Select(u => new PersonDto(u.Id, $"{u.DisplayName} ({u.UserName})"))],
            this.User.IsInRole(SessionAuthenticationHandler.AdminRole),
            found.Count,
            [.. all.Select(s => NowOf(s, records, coming[s.Id]))]));
    }

    private static StageNowDto NowOf(ProjectStage stage, IReadOnlyList<StageRecord> records, IEnumerable<ComingRelease> coming)
    {
        var current = StageRules.Current(stage, records);
        return new StageNowDto(
            stage.Id, current is null ? null : ToDto(current), current is not null && StageRules.HasPassed(stage, records, current.Commit),
            [.. coming.Select(c => new ComingReleaseDto(c.RunId, c.TaskId, c.Title, c.State.ToString(), c.IsDeploying))]);
    }

    /// <summary>Everybody may ask for a release; who may approve it and what it needs are the rules of the stage.</summary>
    [HttpPost("{stageId:guid}/releases")]
    public async Task<IActionResult> Release(Guid projectId, Guid stageId, [FromBody] StartReleaseRequest request, CancellationToken cancellationToken)
    {
        if ((await stages.ListAsync(projectId, cancellationToken)).FirstOrDefault(s => s.Id == stageId) is not { } stage)
        {
            return this.NotFound();
        }

        try
        {
            return this.Ok(new ReleaseStartedResponse((await releases.StartAsync(projectId, stage, request.From, this.User.Identity?.Name, cancellationToken)).Id));
        }
        catch (Exception e) when (e is WorkflowInferenceException or InvalidOperationException)
        {
            return this.BadRequest(new ValidationProblemDto([e.Message]));
        }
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
        return this.Ok(ToDto(stage, await types.ListAsync(cancellationToken)));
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
        return this.Ok(ToDto(stage, await types.ListAsync(cancellationToken)));
    }

    [HttpDelete("{stageId:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Delete(Guid projectId, Guid stageId, CancellationToken cancellationToken) =>
        await stages.DeleteAsync(projectId, stageId, cancellationToken) ? this.NoContent() : this.NotFound();

    private async Task<(ProjectStage Stage, List<string> Errors)> ReadAsync(Guid projectId, Guid id, StageDto request, CancellationToken cancellationToken)
    {
        static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var errors = new List<string>();
        var known = await types.ListAsync(cancellationToken);
        var type = known.FirstOrDefault(t => t.Id == request.TypeId);
        if (request.TypeId is not null && type is null)
        {
            errors.Add("There is no such stage type.");
        }

        if (!Enum.TryParse<StageKind>(type?.Kind.ToString() ?? request.Kind, true, out var kind) || !Enum.IsDefined(kind))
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
            TypeId = type?.Id,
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
        if (request.DeviceId is { } onDevice)
        {
            if ((await devices.ListAsync(cancellationToken)).FirstOrDefault(d => d.Id == onDevice) is not { Address: { } place } || !place.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Choose a device whose address is a URL.");
            }
            else
            {
                stage.DeviceId = onDevice;
                (stage.Address, stage.HealthAddress, stage.VersionAddress) = (DeviceAddress.On(place, stage.Address),
                    stage.HealthAddress is null ? null : DeviceAddress.On(place, stage.HealthAddress), stage.VersionAddress is null ? null : DeviceAddress.On(place, stage.VersionAddress));
            }
        }

        ConnectionKind? server = Enum.TryParse<ConnectionKind>(reach.ToString(), out var parsed) ? parsed : null;
        if (await connections.ChooseAsync(projectId, request.ConnectionId, server, null, null, true, errors, cancellationToken) is { } connection)
        {
            (stage.ConnectionId, stage.Target, stage.CredentialEnvVar) = (connection.Id, connection.Address, connection.CredentialEnvVar);
        }

        stage.TypeId ??= StageTypes.Fitting(stage, known)?.Id;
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
            errors.Add("Say how the stage is reached: pipeline, user@host, docker host, kubernetes context or the labels of a runner.");
        }

        if (reach is StageReach.Ssh or StageReach.Docker or StageReach.Kubernetes or StageReach.Runner && stage.DeployCommand is null)
        {
            errors.Add("A stage reached by ssh, docker, kubernetes or a runner needs a deploy command.");
        }

        if (reach == StageReach.Ssh && stage.Target is not null && !LocalStageCommands.SshTarget.IsMatch(stage.Target))
        {
            errors.Add("The target of ssh is user@host.");
        }

        if (reach == StageReach.Runner && stage.Target is not null)
        {
            // Without a label of its own any runner could be chosen, also one that does not reach the stage.
            var labels = StageAccess.Labels(stage.Target);
            if (labels.Any(l => !StepDefinition.Label.IsMatch(l)) || labels.All(l => l.ToLowerInvariant() is "linux" or "windows"))
            {
                errors.Add("Name a label that only the runners have that reach this stage, such as office.");
            }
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

    private static StageRecordDto ToDto(StageRecord r) =>
        new(r.StageId, r.RunId, r.TaskId, r.TaskTitle, r.Action.ToString(), r.Commit, r.Succeeded, r.Details, r.ApprovedBy, r.At);

    private static StageDto ToDto(ProjectStage s, IReadOnlyList<StageType> types) => new(
        s.Id, s.Name, s.Order, s.Kind.ToString(), s.ReachedBy.ToString(), s.Target, s.DeployCommand, s.RollbackCommand, s.CredentialEnvVar,
        s.Address, s.HealthAddress, s.VersionAddress, s.NeedsApproval, s.ApproverIds, s.NeedsPreviousStage, s.ConnectionId, s.TypeId,
        types.FirstOrDefault(t => t.Id == s.TypeId)?.Name, s.DeviceId);
}
