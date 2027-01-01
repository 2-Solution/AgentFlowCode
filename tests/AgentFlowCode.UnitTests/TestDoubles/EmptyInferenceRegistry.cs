namespace AgentFlowCode.UnitTests.TestDoubles;

using AgentFlowCode.Application.Inference;
using AgentFlowCode.Domain;

/// <summary>Inference registry without registered systems (stub-only workflows need none).</summary>
public sealed class EmptyInferenceRegistry : IInferenceSystemRegistry
{
    public Task<IReadOnlyDictionary<string, InferenceSystem>> LoadAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, InferenceSystem>>(new Dictionary<string, InferenceSystem>());

    public Task<InferenceSystem?> GetDefaultAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<InferenceSystem?>(null);
}
