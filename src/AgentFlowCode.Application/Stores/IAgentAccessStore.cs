namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

/// <summary>What was chosen for the coding agents; an agent without an entry was not set up here.</summary>
public interface IAgentAccessStore
{
    /// <returns>The choices with their endpoint, if it still exists.</returns>
    Task<IReadOnlyList<(AgentAccess Access, InferenceSystem? Endpoint)>> ListAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(AgentAccess access, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string harness, CancellationToken cancellationToken = default);
}
