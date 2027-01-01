namespace AgentFlowCode.Application.Assistant;

using AgentFlowCode.Domain;

/// <summary>What a person and the AI said to each other, and what the AI suggested. Everything belongs to one person.</summary>
public interface IConversationStore
{
    /// <summary>The newest messages, oldest first.</summary>
    Task<IReadOnlyList<ConversationMessage>> ListMessagesAsync(Guid userId, int newest, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Suggestion>> ListSuggestionsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Saves a message together with what was suggested in it.</summary>
    Task AddAsync(ConversationMessage message, IReadOnlyList<Suggestion> suggestions, CancellationToken cancellationToken = default);

    /// <summary>Changes the state if it is still the expected one, so a second click does nothing.</summary>
    Task<bool> ChangeStateAsync(Guid userId, Guid id, SuggestionState from, SuggestionState to, string? problem = null, CancellationToken cancellationToken = default);

    Task ClearAsync(Guid userId, CancellationToken cancellationToken = default);
}

public interface IAccessKeyStore
{
    Task<IReadOnlyList<AccessKey>> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    Task AddAsync(AccessKey key, CancellationToken cancellationToken = default);

    Task<bool> RemoveAsync(Guid userId, Guid id, CancellationToken cancellationToken = default);

    /// <summary>The key and its person; null when it is unknown or over, or the person is disabled.</summary>
    Task<(AccessKey Key, User User)?> FindAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken = default);
}
