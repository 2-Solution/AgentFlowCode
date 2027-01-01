namespace AgentFlowCode.Domain;

/// <summary>The occasions on which somebody has to act for a resource (ADR 0055).</summary>
public enum Duty
{
    /// <summary>It does not answer.</summary>
    Outage,

    /// <summary>Its address or its credential has to change.</summary>
    Access,

    /// <summary>A project wants to use it.</summary>
    Use,
}

/// <summary>Who acts when. Several people can share a duty; without one it is up to the administrators.</summary>
public sealed class Responsibility
{
    /// <summary>A connection, a model endpoint or a stage.</summary>
    public Guid ResourceId { get; set; }

    public Duty Duty { get; set; }

    public Guid UserId { get; set; }
}
