namespace AgentFlowCode.Domain;

public enum AccessBy
{
    Subscription,
    ApiKey,

    /// <summary>A registered model endpoint; no account of the maker of the program.</summary>
    Endpoint,
}

/// <summary>How a coding agent reaches its model (ADR 0053). The program and the model are two choices.</summary>
public sealed class AgentAccess
{
    public string Harness { get; set; } = string.Empty;

    public AccessBy By { get; set; }

    public Guid? InferenceSystemId { get; set; }

    /// <summary>Null takes the one of the endpoint or of the program.</summary>
    public string? Model { get; set; }
}
