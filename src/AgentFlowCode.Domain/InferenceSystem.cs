namespace AgentFlowCode.Domain;

/// <summary>
/// A registered inference server (LLM endpoint) the workflow agent nodes bind
/// to by name. Lives above the projects: workflows reference it by name, the
/// executor resolves the reference at run time (ADR 0011).
/// </summary>
public sealed class InferenceSystem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Unique name workflows reference in their <c>inference:</c> section.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Endpoint type; currently only "openai-compatible".</summary>
    public string Type { get; set; } = "openai-compatible";

    /// <summary>Base URL of the OpenAI-compatible endpoint (e.g. http://host/v1).</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Model used when a node does not name one.</summary>
    public string DefaultModel { get; set; } = string.Empty;

    /// <summary>Additional models the system offers (informational this slice).</summary>
    public List<string> Models { get; set; } = [];

    /// <summary>
    /// Name of the environment variable holding the API key. Never the key
    /// itself: secrets do not enter the database or the repository (ADR 0012);
    /// the value is read at execution time.
    /// </summary>
    public string? ApiKeyEnvVar { get; set; }

    public string? Notes { get; set; }

    /// <summary>True for the system used when a node names no explicit binding.</summary>
    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
