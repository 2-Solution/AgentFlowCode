namespace AgentFlowCode.Application.Devices;

using AgentFlowCode.Domain;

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
