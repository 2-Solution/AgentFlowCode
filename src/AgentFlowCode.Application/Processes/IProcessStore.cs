namespace AgentFlowCode.Application.Processes;

using AgentFlowCode.Domain;

public interface IProcessStore
{
    Task<IReadOnlyList<ProcessRecord>> ListAsync(CancellationToken cancellationToken = default);

    Task<ProcessRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <returns>False when somebody else changed it since the revision before.</returns>
    Task<bool> SaveAsync(ProcessRecord process, CancellationToken cancellationToken = default);

    /// <returns>False when it does not exist or a backlog uses it.</returns>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
