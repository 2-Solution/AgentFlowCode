namespace AgentFlowCode.Domain;

/// <summary>Lets a program of a person use the tools over MCP (ADR 0052). Only the hash is kept.</summary>
public sealed class AccessKey
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string TokenHash { get; set; } = string.Empty;

    /// <summary>False: the program only reads.</summary>
    public bool MayChange { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }
}
