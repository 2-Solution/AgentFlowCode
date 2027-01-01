namespace AgentFlowCode.Application.Inference;

using AgentFlowCode.Domain;

/// <summary>
/// Read access to the inference-system registry at run time (ADR 0011):
/// workflow YAML binds agent nodes to systems by name, the registry resolves
/// those names to the configured endpoint.
/// </summary>
public interface IInferenceSystemRegistry
{
    /// <summary>All registered systems, keyed by name (ordinal).</summary>
    Task<IReadOnlyDictionary<string, InferenceSystem>> LoadAllAsync(CancellationToken cancellationToken = default);

    /// <summary>The system flagged as default, if any.</summary>
    Task<InferenceSystem?> GetDefaultAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Registry snapshot handed to the workflow factory at run start; the API key
/// itself is NOT part of it — the executor reads the env variable named by
/// <see cref="InferenceSystem.ApiKeyEnvVar"/> at execution time (ADR 0012).
/// </summary>
public sealed record InferenceResolution(
    IReadOnlyDictionary<string, InferenceSystem> Systems,
    InferenceSystem? Default);
