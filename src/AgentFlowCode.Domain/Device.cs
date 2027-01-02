namespace AgentFlowCode.Domain;

/// <summary>A thing that is there although nothing is set up with it: a laptop, a phone, a server (ADR 0070).</summary>
public sealed class Device
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public DeviceKind Kind { get; set; } = DeviceKind.Server;

    /// <summary>A URL, or a host with a port; null when nothing asks whether it is there.</summary>
    public string? Address { get; set; }

    /// <summary>How people get to it, in their words.</summary>
    public string? Access { get; set; }

    /// <summary>What it is connected with: other devices.</summary>
    public List<Guid> ConnectedWith { get; set; } = [];

    public string? SavedBy { get; set; }
}

public enum DeviceKind
{
    Server,
    Computer,
    Phone,
    Service,
}

/// <summary>Since when something can be reached, or not any more.</summary>
public sealed class ReachMark
{
    /// <summary>"stage:", "connection:" or "device:" and the id.</summary>
    public string Key { get; set; } = string.Empty;

    public DateTimeOffset? LastReached { get; set; }

    /// <summary>The first look that failed after the last that did not; null while it answers.</summary>
    public DateTimeOffset? MissingSince { get; set; }
}
