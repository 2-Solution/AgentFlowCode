namespace AgentFlowCode.Api.Contracts;

/// <summary>A place outside that projects work with (ADR 0055).</summary>
/// <param name="Credential">none, variable or token; a stored token itself is never given out.</param>
/// <param name="MayChangeAccess">The reader may change address and credential.</param>
/// <param name="MayChangeUse">The reader decides which projects use it.</param>
public sealed record ConnectionDto(
    Guid Id,
    string Name,
    string Kind,
    string? Address,
    string Credential,
    string? CredentialVariable,
    bool ForAllProjects,
    IReadOnlyList<PersonDto> Projects,
    IReadOnlyList<ConnectionUseDto> Uses,
    bool MayChangeAccess,
    bool MayChangeUse,
    IReadOnlyList<string>? ReadTools = null,
    IReadOnlyList<string>? ChangeTools = null);

/// <summary>A tool a tool server offers (ADR 0067).</summary>
/// <param name="Changes">It does not say of itself that it only reads.</param>
public sealed record OfferedToolDto(string Name, string Description, bool Changes);

/// <summary>An agent of a run used a tool.</summary>
/// <param name="About">The ticket or page it was about.</param>
public sealed record ToolUseDto(string NodeId, string Tool, string? About, DateTimeOffset At, string? Problem);

/// <param name="Kind">Repository, Backlog or Stage.</param>
public sealed record ConnectionUseDto(string Kind, Guid Id, string Name, Guid ProjectId, string ProjectName);

/// <param name="IsAdministrator">The reader may add connections and say who is responsible.</param>
public sealed record ConnectionsResponse(IReadOnlyList<ConnectionDto> Connections, bool IsAdministrator);

/// <param name="Credential">none, variable or token.</param>
/// <param name="Token">Empty keeps the stored one.</param>
/// <param name="ReadTools">Accepted tools of a tool server that only read; null keeps them.</param>
/// <param name="ChangeTools">Accepted tools that change something; null keeps them.</param>
public sealed record SaveConnectionRequest(
    string Name,
    string Kind,
    string? Address,
    string Credential,
    string? CredentialVariable,
    string? Token,
    bool ForAllProjects,
    IReadOnlyList<Guid>? ProjectIds,
    IReadOnlyList<string>? ReadTools = null,
    IReadOnlyList<string>? ChangeTools = null);

/// <param name="Duty">Outage, Access or Use.</param>
public sealed record ResponsibilityDto(Guid ResourceId, string Duty, Guid UserId);

/// <param name="Administrators">Who acts where nobody is named.</param>
public sealed record ResponsibilitiesResponse(
    IReadOnlyList<ResponsibilityDto> Responsibilities, IReadOnlyList<PersonDto> People, IReadOnlyList<Guid> Administrators, bool MayChange);

/// <summary>A ticket another system sends (ADR 0057). What is missing stays as it is; a new one needs a title.</summary>
/// <param name="Id">Its name in that system; the same id changes the same ticket.</param>
/// <param name="State">open, inProgress, done or closed.</param>
public sealed record InboxTicket(string? Id, string? Title = null, string? Description = null, string? Type = null, IReadOnlyList<string>? Labels = null, string? State = null);

public sealed record InboxAnswer(string Id, bool IsNew, Guid? TaskId);

/// <param name="Name">What a backlog takes as its key.</param>
/// <param name="Address">Address of a repository; null for a project of a tracker.</param>
/// <param name="HasTickets">A backlog can read it.</param>
/// <param name="IsReadOnly">The account may surely not write.</param>
public sealed record ConnectionPlaceDto(string Name, string? Title, string? Address, bool HasTickets, bool IsReadOnly);

/// <param name="IsListed">False when this kind of connection has nothing to list.</param>
/// <param name="IsComplete">False when the account reaches more.</param>
public sealed record ConnectionContentDto(bool IsListed, string? Account, IReadOnlyList<ConnectionPlaceDto> Places, bool IsComplete, string? Problem, string? Note = null);
