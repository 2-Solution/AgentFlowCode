namespace AgentFlowCode.Domain;

/// <summary>A machine or container that does steps for us and connects by itself (ADR 0060).</summary>
public sealed class Runner
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    /// <summary>Only the hash of its key is kept.</summary>
    public string KeyHash { get; set; } = string.Empty;

    /// <summary>"linux" or "windows".</summary>
    public string System { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    /// <summary>What a step may ask for, such as "gpu"; the system is always one of them.</summary>
    public List<string> Labels { get; set; } = [];

    /// <summary>It stays registered and gets no steps.</summary>
    public bool IsPaused { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastSeenAt { get; set; }
}
