namespace AgentFlowCode.Api.Contracts;

/// <param name="Page">Path of the page it is about.</param>
/// <param name="Weight">"Small" belongs on its page, "Important" on the dashboard, "Risk" everywhere.</param>
/// <param name="Title">What a yes does; null when there is nothing to do by itself.</param>
public sealed record HintDto(
    Guid Id, string Page, string Weight, string Text, Guid RuleId, string Rule, string? Title, IReadOnlyList<EffectLine> Effect, string State, string? Problem);

public sealed record HintsResponse(IReadOnlyList<HintDto> Hints);

/// <param name="Key">Names a rule everybody begins with; otherwise its id.</param>
/// <param name="Before">The sentence before the last change.</param>
public sealed record HelpRuleDto(Guid Id, string Text, string? Before, bool IsOn, int Yes, int No);

/// <param name="Model">Who judges; null when no model is set up.</param>
/// <param name="LookedBy">Who judged last.</param>
/// <param name="Seen">The facts that were looked at last.</param>
public sealed record HelpDto(bool IsOn, string? Model, DateTimeOffset? LookedAt, string? LookedBy, string? Problem, IReadOnlyList<string> Seen, IReadOnlyList<HelpRuleDto> Rules);

public sealed record SaveHelpRequest(bool IsOn);

public sealed record SaveHelpRuleRequest(string? Text, bool? IsOn);

/// <param name="Source">Where it came from, in words.</param>
public sealed record FactDto(Guid Id, Guid? ProjectId, string Text, string Source, string? SavedBy, DateTimeOffset SavedAt);

/// <param name="ProjectId">Null when it is about the person who saves it.</param>
public sealed record SaveFactRequest(string? Text, Guid? ProjectId, string? Source);

/// <param name="Kind">"Server", "Computer", "Phone" or "Service".</param>
/// <param name="Access">How people get to it.</param>
public sealed record SaveDeviceRequest(string? Name, string? Kind, string? Address, string? Access, IReadOnlyList<Guid>? ConnectedWith);

/// <param name="MissingSince">Since when it does not answer; null while it does, or when nothing asks.</param>
public sealed record DeviceDto(
    Guid Id, string Name, string Kind, string? Address, string? Access, IReadOnlyList<Guid> ConnectedWith, string? SavedBy, DateTimeOffset? LastReached, DateTimeOffset? MissingSince);
