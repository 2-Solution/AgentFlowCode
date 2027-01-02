namespace AgentFlowCode.Api.Contracts;

/// <param name="Kind">"Server", "Computer", "Phone" or "Service".</param>
/// <param name="Access">How people get to it.</param>
public sealed record SaveDeviceRequest(string? Name, string? Kind, string? Address, string? Access, IReadOnlyList<Guid>? ConnectedWith);

/// <param name="MissingSince">Since when it does not answer; null while it does, or when nothing asks.</param>
public sealed record DeviceDto(
    Guid Id, string Name, string Kind, string? Address, string? Access, IReadOnlyList<Guid> ConnectedWith, string? SavedBy, DateTimeOffset? LastReached, DateTimeOffset? MissingSince);
