namespace AgentFlowCode.Domain;

/// <summary>
/// A declarative workflow definition stored as YAML (MAF declarative base syntax
/// with AgentFlow extensions, see docs/adr/0002-declarative-yaml-format.md).
/// </summary>
public sealed class WorkflowDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TaskId { get; set; }

    /// <summary>The raw YAML definition.</summary>
    public string Yaml { get; set; } = string.Empty;

    /// <summary>Workflow id as declared in the YAML (<c>id:</c>), if valid.</summary>
    public string? WorkflowId { get; set; }

    /// <summary>Human readable title as declared in the YAML (<c>title:</c>), if valid.</summary>
    public string? Title { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
