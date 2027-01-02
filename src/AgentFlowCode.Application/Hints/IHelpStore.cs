namespace AgentFlowCode.Application.Hints;

using AgentFlowCode.Domain;

/// <summary>Rules for help, hints and what was looked at. Everything belongs to one person (ADR 0069).</summary>
public interface IHelpStore
{
    /// <summary>The rules of a person; the first time those everybody begins with.</summary>
    Task<IReadOnlyList<HelpRule>> ListRulesAsync(Guid userId, CancellationToken cancellationToken = default);

    Task SaveRuleAsync(HelpRule rule, CancellationToken cancellationToken = default);

    Task<bool> DeleteRuleAsync(Guid userId, Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Hint>> ListHintsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task AddHintsAsync(IReadOnlyList<Hint> hints, CancellationToken cancellationToken = default);

    /// <summary>Changes the state if it is still the expected one, so a second click does nothing.</summary>
    Task<bool> ChangeHintAsync(Guid userId, Guid id, HintState from, HintState to, string? problem = null, CancellationToken cancellationToken = default);

    Task<HelpLook> GetLookAsync(Guid userId, CancellationToken cancellationToken = default);

    Task SaveLookAsync(HelpLook look, CancellationToken cancellationToken = default);
}

/// <summary>What person and AI both know (ADR 0069).</summary>
public interface IFactStore
{
    /// <summary>What is known about a person and about a project, oldest first.</summary>
    Task<IReadOnlyList<KnownFact>> ListAsync(Guid? userId, Guid? projectId, CancellationToken cancellationToken = default);

    Task<KnownFact?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task SaveAsync(KnownFact fact, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <summary>Things people wrote down, and since when what is set up can be reached (ADR 0070).</summary>
public interface IDeviceStore
{
    Task<IReadOnlyList<Device>> ListAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(Device device, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, ReachMark>> ListMarksAsync(CancellationToken cancellationToken = default);

    /// <summary>Writes down what a look found.</summary>
    Task MarkAsync(string key, bool isReached, DateTimeOffset at, CancellationToken cancellationToken = default);

    /// <summary>Forgets marks of things that are gone.</summary>
    Task KeepMarksAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default);
}
