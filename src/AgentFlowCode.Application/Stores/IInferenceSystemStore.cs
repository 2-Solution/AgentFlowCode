namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

/// <summary>
/// Persistence port for the inference-system registry (ADR 0011).
/// </summary>
public interface IInferenceSystemStore
{
    Task<IReadOnlyList<InferenceSystem>> ListAsync(CancellationToken cancellationToken = default);

    Task<InferenceSystem?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<InferenceSystem?> GetByNameAsync(string name, CancellationToken cancellationToken = default);

    Task AddAsync(InferenceSystem system, CancellationToken cancellationToken = default);

    Task UpdateAsync(InferenceSystem system, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Removes the default flag from every other system (call after setting a new default).</summary>
    Task ClearDefaultExceptAsync(Guid id, CancellationToken cancellationToken = default);
}
