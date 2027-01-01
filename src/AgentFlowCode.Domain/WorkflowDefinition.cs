namespace AgentFlowCode.Domain;

/// <summary>
/// A workflow of the catalog: any number of declarative workflow definitions
/// (YAML, ADR 0002) that tasks reference by id. The catalog replaces the
/// first-slice model where every task carried its own YAML copy.
/// </summary>
public sealed class WorkflowDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Catalog name (human readable, shown in lists and pickers).</summary>
    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>Free-form version label of the definition (e.g. "1.0").</summary>
    public string Version { get; set; } = "1.0";

    /// <summary>The raw declarative YAML definition.</summary>
    public string Yaml { get; set; } = string.Empty;

    /// <summary>Workflow id as declared in the YAML (<c>id:</c>), if valid.</summary>
    public string? WorkflowId { get; set; }

    /// <summary>Human readable title as declared in the YAML (<c>title:</c>), if valid.</summary>
    public string? Title { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
