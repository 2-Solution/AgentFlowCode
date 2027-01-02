namespace AgentFlowCode.Api.Controllers;

using System.Security.Claims;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.Users;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Stages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Code hosts, trackers and servers, set up once for all, some or one project
/// (ADR 0055). Everybody sees them. Administrators add and delete them; who is
/// responsible for the access or the use of one changes just that.
/// </summary>
[ApiController]
[Route("api/connections")]
[Produces("application/json")]
public sealed class ConnectionsController(
    IConnectionStore store, IResponsibilityStore responsibilities, IProjectStore projects, Connections connections, ConnectionContents contents, IToolServers toolServers, INotifier notifier, ILogger<ConnectionsController> logger) : ControllerBase
{
    private bool IsAdministrator => this.User.IsInRole(SessionAuthenticationHandler.AdminRole);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var all = await store.ListAsync(cancellationToken);
        var uses = (await store.ListUsesAsync(cancellationToken)).ToLookup(u => u.ConnectionId);
        var names = (await projects.ListAsync(cancellationToken)).ToDictionary(p => p.Id, p => p.Name);
        var mine = await this.DutiesAsync(cancellationToken);
        return this.Ok(new ConnectionsResponse([.. all.Select(c => new ConnectionDto(
            c.Id, c.Name, c.Kind.ToString(), c.Address,
            c.ProtectedToken is not null ? "token" : c.CredentialEnvVar is not null ? "variable" : "none", c.ProtectedToken is null ? c.CredentialEnvVar : null,
            c.ForAllProjects, [.. c.ProjectIds.Where(names.ContainsKey).Select(id => new PersonDto(id, names[id])).OrderBy(p => p.Name)],
            [.. uses[c.Id].Select(u => new ConnectionUseDto(u.Kind.ToString(), u.Id, u.Name, u.ProjectId, u.ProjectName))],
            this.IsAdministrator || mine.Contains((c.Id, Duty.Access)), this.IsAdministrator || mine.Contains((c.Id, Duty.Use)), c.ReadTools, c.ChangeTools))], this.IsAdministrator));
    }

    [HttpGet("{id:guid}/state")]
    public async Task<IActionResult> State(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } connection)
        {
            return this.NotFound();
        }

        var (answers, details, calls) = await connections.LookAsync(connection, cancellationToken);
        return this.Ok(new StageStateDto(answers, null, details, calls?.ToString()));
    }

    /// <summary>The repositories and projects its account reaches.</summary>
    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Content(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } connection)
        {
            return this.NotFound();
        }

        return this.Ok(await contents.ReadAsync(connection, cancellationToken) is { } content
            ? new ConnectionContentDto(true, content.Account, [.. content.Places.Select(p => new ConnectionPlaceDto(p.Name, p.Title, p.Address, p.HasTickets, p.IsReadOnly))], content.IsComplete, content.Problem, content.Note)
            : new ConnectionContentDto(false, null, [], true, null));
    }

    /// <summary>What a tool server offers, for the one who chooses what agents get.</summary>
    [HttpGet("{id:guid}/tools")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Tools(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { Kind: ConnectionKind.Mcp } connection)
        {
            return this.NotFound();
        }

        try
        {
            return this.Ok((await toolServers.OfferedAsync(connection, cancellationToken)).Select(t => new OfferedToolDto(t.Name, t.Description, t.Changes)).ToList());
        }
        catch (InvalidOperationException e)
        {
            return this.BadRequest(new ValidationProblemDto([char.ToUpperInvariant(e.Message[0]) + e.Message[1..]]));
        }
    }

    /// <summary>Posts a message that says only that the channel works.</summary>
    [HttpPost("{id:guid}/try")]
    public async Task<IActionResult> Try(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { IsChannel: true } channel)
        {
            return this.NotFound();
        }

        if (!this.IsAdministrator && !(await this.DutiesAsync(cancellationToken)).Any(d => d.Item1 == id))
        {
            return this.Forbid();
        }

        return await notifier.TryAsync(channel, cancellationToken) is { } problem
            ? this.BadRequest(new ValidationProblemDto([$"It did not arrive: {problem}."])) : this.NoContent();
    }

    [HttpPost]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Add([FromBody] SaveConnectionRequest request, CancellationToken cancellationToken)
    {
        var connection = new Connection();
        if (!Enum.TryParse<ConnectionKind>(request.Kind, true, out var kind) || !Enum.IsDefined(kind))
        {
            return this.BadRequest(new ValidationProblemDto([$"Kind is one of: {string.Join(", ", Enum.GetNames<ConnectionKind>())}."]));
        }

        connection.Kind = kind;
        return await this.SaveAsync(connection, request, cancellationToken);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveConnectionRequest request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } connection)
        {
            return this.NotFound();
        }

        if (!this.IsAdministrator)
        {
            // What agents may do in another system is not a question of access or of use.
            if ((request.ReadTools is { } read && !read.ToHashSet().SetEquals(connection.ReadTools)) || (request.ChangeTools is { } change && !change.ToHashSet().SetEquals(connection.ChangeTools)))
            {
                return this.Forbid();
            }

            var mine = await this.DutiesAsync(cancellationToken);
            var credential = connection.ProtectedToken is not null ? "token" : connection.CredentialEnvVar is not null ? "variable" : "none";
            var access = Text(request.Address) != connection.Address || request.Credential != credential || Text(request.Token) is not null
                || (credential == "variable" && Text(request.CredentialVariable) != connection.CredentialEnvVar);
            var use = request.ForAllProjects != connection.ForAllProjects || !connection.ProjectIds.ToHashSet().SetEquals(request.ProjectIds ?? []);
            var (mayAccess, mayUse) = (mine.Contains((id, Duty.Access)), mine.Contains((id, Duty.Use)));
            if ((access && !mayAccess) || (use && !mayUse) || (!mayAccess && !mayUse))
            {
                return this.Forbid();
            }

            if (request.Credential == "variable" && Text(request.CredentialVariable) != connection.CredentialEnvVar)
            {
                // A variable can hold the secret of something else entirely.
                return this.BadRequest(new ValidationProblemDto(["Only an administrator names a variable of the server; enter the token instead."]));
            }
        }

        return await this.SaveAsync(connection, request, cancellationToken);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var uses = (await store.ListUsesAsync(cancellationToken)).Where(u => u.ConnectionId == id).ToList();
        if (uses.Count > 0)
        {
            return this.Conflict(new ValidationProblemDto([$"Still used by {Names(uses)}."]));
        }

        if (!await store.DeleteAsync(id, cancellationToken))
        {
            return this.NotFound();
        }

        Credentials.Forget(id);
        await responsibilities.SetAsync(id, [], cancellationToken);
        logger.LogInformation("Deleted connection {ConnectionId}", id);
        return this.NoContent();
    }

    private async Task<IActionResult> SaveAsync(Connection connection, SaveConnectionRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var (name, address, token) = (Text(request.Name), Text(request.Address), Text(request.Token));
        if (name is null or { Length: > 200 })
        {
            errors.Add("A connection needs a name of at most 200 characters.");
        }
        else if ((await store.ListAsync(cancellationToken)).Any(c => c.Id != connection.Id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"There is a connection '{name}' already.");
        }

        if (connection.Kind == ConnectionKind.Git)
        {
            address = address?.TrimEnd('/');
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !GitAddress.IsRemote(address) || (uri.Scheme == "ssh" ? uri.UserInfo.Contains(':') : uri.UserInfo.Length > 0))
            {
                errors.Add("The address is https://server, or ssh://user@server.");
            }
        }
        else if (connection.IsChannel)
        {
            // Lists show the address; whoever knows that of a channel can post in it.
            if (address is not null || request.Credential == "none")
            {
                errors.Add("The address of a channel is its secret; enter it as the credential.");
            }
            else if (token is not null && (!Uri.TryCreate(token, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            {
                errors.Add("The address of a channel is a http or https URL.");
            }
        }
        else if (!connection.IsServer)
        {
            address = address?.TrimEnd('/');
            if (address is null ? connection.NeedsAddress
                : !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
            {
                errors.Add("The address is a http or https URL without a user.");
            }
        }
        else if (address is null)
        {
            errors.Add("Say how the server is reached: user@host, docker host or kubernetes context.");
        }
        else if (connection.Kind == ConnectionKind.Ssh && !LocalStageCommands.SshTarget.IsMatch(address))
        {
            errors.Add("The address of a server for ssh is user@host.");
        }

        if (connection.Kind == ConnectionKind.Webhook && request.Credential == "none")
        {
            errors.Add("A system that sends tickets needs a token; without one anybody could.");
        }

        var projectIds = request.ForAllProjects ? [] : (request.ProjectIds ?? []).Distinct().ToList();
        var known = (await projects.ListAsync(cancellationToken)).Select(p => p.Id).ToHashSet();
        projectIds.RemoveAll(id => !known.Contains(id));
        if (!request.ForAllProjects && projectIds.Count == 0)
        {
            errors.Add("Choose the projects that may use it, or all.");
        }

        var cutOff = (await store.ListUsesAsync(cancellationToken))
            .Where(u => u.ConnectionId == connection.Id && !request.ForAllProjects && !projectIds.Contains(u.ProjectId)).ToList();
        if (cutOff.Count > 0)
        {
            errors.Add($"Still used by {Names(cutOff)}; take it away there first.");
        }

        var (reference, kept) = (connection.CredentialEnvVar, connection.ProtectedToken);
        switch (request.Credential)
        {
            case "none":
                (reference, kept) = (null, null);
                break;
            case "variable":
                (reference, kept) = (Text(request.CredentialVariable), null);
                if (reference is null || !LocalStageCommands.VariableName.IsMatch(reference))
                {
                    errors.Add("Give the NAME of an environment variable, never the credential itself.");
                }

                break;
            case "token" when connection.IsServer:
                errors.Add("Keys of servers stay with the service that runs the commands; name their variable.");
                break;
            case "token" when token is not null:
                (reference, kept) = (Credentials.ReferenceTo(connection.Id), connections.Protect(token));
                break;
            case "token" when kept is null:
                errors.Add("Enter the token.");
                break;
            case "token":
                break;
            default:
                errors.Add("Credential is none, variable or token.");
                break;
        }

        var (readTools, changeTools) = (request.ReadTools ?? connection.ReadTools, request.ChangeTools ?? connection.ChangeTools);
        if (connection.Kind != ConnectionKind.Mcp && readTools.Count + changeTools.Count > 0)
        {
            errors.Add("Only a tool server has tools.");
        }
        else if (readTools.Count + changeTools.Count > 200 || readTools.Concat(changeTools).Any(t => t is null or { Length: 0 or > 200 }) || readTools.Intersect(changeTools).Any())
        {
            errors.Add("Name at most 200 tools, each as reading or as changing.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        (connection.Name, connection.Address, connection.ForAllProjects, connection.ProjectIds) = (name!, address, request.ForAllProjects, projectIds);
        (connection.CredentialEnvVar, connection.ProtectedToken) = (reference, kept);
        (connection.ReadTools, connection.ChangeTools) = ([.. readTools.Distinct()], [.. changeTools.Distinct()]);
        await store.SaveAsync(connection, cancellationToken);
        if (kept is null)
        {
            Credentials.Forget(connection.Id);
        }
        else if (token is not null)
        {
            Credentials.Keep(connection.Id, token);
        }

        logger.LogInformation("Saved connection {ConnectionId}", connection.Id);
        return this.Ok(new PersonDto(connection.Id, connection.Name));
    }

    private async Task<HashSet<(Guid ResourceId, Duty Duty)>> DutiesAsync(CancellationToken cancellationToken) =>
        Guid.TryParse(this.User.FindFirstValue(ClaimTypes.NameIdentifier), out var me)
            ? [.. (await responsibilities.ListAsync(cancellationToken)).Where(r => r.UserId == me).Select(r => (r.ResourceId, r.Duty))] : [];

    private static string Names(IEnumerable<ConnectionUse> uses) => string.Join(", ", uses.Select(u => $"{u.ProjectName} / {u.Name}"));

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Who acts when for a resource (ADR 0055).</summary>
[ApiController]
[Route("api/responsibilities")]
[Produces("application/json")]
public sealed class ResponsibilitiesController(IResponsibilityStore store, IUserStore users) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var people = (await users.ListAsync(cancellationToken)).Where(u => !u.IsDisabled).ToList();
        var ids = people.Select(p => p.Id).ToHashSet();
        return this.Ok(new ResponsibilitiesResponse(
            [.. (await store.ListAsync(cancellationToken)).Where(r => ids.Contains(r.UserId)).Select(r => new ResponsibilityDto(r.ResourceId, r.Duty.ToString(), r.UserId))],
            [.. people.Select(u => new PersonDto(u.Id, u.DisplayName))], [.. people.Where(u => u.IsAdmin).Select(u => u.Id)],
            this.User.IsInRole(SessionAuthenticationHandler.AdminRole)));
    }

    [HttpPut("{resourceId:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Set(Guid resourceId, [FromBody] IReadOnlyList<ResponsibilityDto> request, CancellationToken cancellationToken)
    {
        var known = (await users.ListAsync(cancellationToken)).Select(u => u.Id).ToHashSet();
        var wanted = new List<Responsibility>();
        foreach (var entry in request.DistinctBy(r => (r.Duty, r.UserId)))
        {
            if (!Enum.TryParse<Duty>(entry.Duty, out var duty) || !Enum.IsDefined(duty) || !known.Contains(entry.UserId))
            {
                return this.BadRequest(new ValidationProblemDto(["A duty is Outage, Access or Use, and its person has to exist."]));
            }

            wanted.Add(new Responsibility { ResourceId = resourceId, Duty = duty, UserId = entry.UserId });
        }

        await store.SetAsync(resourceId, wanted, cancellationToken);
        return this.NoContent();
    }
}
