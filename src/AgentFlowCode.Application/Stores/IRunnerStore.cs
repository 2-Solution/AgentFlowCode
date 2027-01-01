namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

public interface IRunnerStore
{
    Task<IReadOnlyList<Runner>> ListAsync(CancellationToken cancellationToken = default);

    Task<Runner?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Runner?> FindByKeyAsync(string keyHash, CancellationToken cancellationToken = default);

    Task SaveAsync(Runner runner, CancellationToken cancellationToken = default);

    Task SeenAsync(Guid id, string version, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
