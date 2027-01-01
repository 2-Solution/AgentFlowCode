namespace AgentFlowCode.Api.Contracts;

/// <param name="Model">Who answers; null when no model is set up.</param>
/// <param name="Problem">Why the last message got no answer.</param>
public sealed record ConversationDto(
    string? Model, bool IsThinking, string? Problem, IReadOnlyList<ConversationMessageDto> Messages);

/// <param name="Shows">Parts of the app that belong to the text.</param>
/// <param name="Questions">What the AI needs to know, to be answered one after the other.</param>
public sealed record ConversationMessageDto(
    long Id, bool FromPerson, string Text, DateTimeOffset At,
    IReadOnlyList<ShownPart> Shows, IReadOnlyList<AskedQuestion> Questions, IReadOnlyList<SuggestionDto> Suggestions);

/// <param name="Kind">"task", "project", "workflow", "ai" or "resources".</param>
public sealed record ShownPart(string Kind, Guid? Id);

public sealed record AskedQuestion(string Question, IReadOnlyList<string> Choices);

/// <param name="State">"Open", "Running", "Done", "Failed" or "Declined".</param>
public sealed record SuggestionDto(Guid Id, string Title, IReadOnlyList<EffectLine> Effect, string State, string? Problem);

/// <param name="Name">What is set, in plain words.</param>
public sealed record EffectLine(string Name, string Value);

/// <param name="Page">Path of the page the person looks at.</param>
public sealed record SayRequest(string? Text, string? Page);

public sealed record AccessKeyDto(Guid Id, string Name, bool MayChange, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt);

public sealed record CreateAccessKeyRequest(string? Name, bool MayChange);

/// <param name="Token">Shown once; only its hash is kept.</param>
public sealed record AccessKeyCreatedDto(AccessKeyDto Key, string Token);
