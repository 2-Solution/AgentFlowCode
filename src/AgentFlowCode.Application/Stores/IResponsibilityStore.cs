namespace AgentFlowCode.Application.Stores;

using AgentFlowCode.Domain;

public interface IResponsibilityStore
{
    Task<IReadOnlyList<Responsibility>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces who is responsible for one resource.</summary>
    Task SetAsync(Guid resourceId, IReadOnlyList<Responsibility> responsibilities, CancellationToken cancellationToken = default);
}
