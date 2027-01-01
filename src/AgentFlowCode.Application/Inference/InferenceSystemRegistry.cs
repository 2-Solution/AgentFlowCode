namespace AgentFlowCode.Application.Inference;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;

/// <summary>
/// Default registry over the inference-system store: loads all systems and
/// derives the default from the <see cref="InferenceSystem.IsDefault"/> flag.
/// </summary>
public sealed class InferenceSystemRegistry(IInferenceSystemStore store) : IInferenceSystemRegistry
{
    public async Task<IReadOnlyDictionary<string, InferenceSystem>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        var systems = await store.ListAsync(cancellationToken);
        return systems.ToDictionary(s => s.Name, s => s, StringComparer.Ordinal);
    }

    public async Task<InferenceSystem?> GetDefaultAsync(CancellationToken cancellationToken = default)
    {
        var systems = await store.ListAsync(cancellationToken);
        return systems.FirstOrDefault(s => s.IsDefault);
    }
}
