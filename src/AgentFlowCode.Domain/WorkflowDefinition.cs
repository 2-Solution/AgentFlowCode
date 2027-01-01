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

    /// <summary>
    /// Project this workflow belongs to (ADR 0020). Null for a global
    /// catalog workflow; set for a project-scoped custom workflow (e.g. one
    /// adopted from a repository-derived draft). Soft reference, no foreign
    /// key — deleting a project leaves its custom workflows in the catalog.
    /// </summary>
    public Guid? ProjectId { get; set; }

    /// <summary>The raw declarative YAML definition.</summary>
    public string Yaml { get; set; } = string.Empty;

    /// <summary>Workflow id as declared in the YAML (<c>id:</c>), if valid.</summary>
    public string? WorkflowId { get; set; }

    /// <summary>Human readable title as declared in the YAML (<c>title:</c>), if valid.</summary>
    public string? Title { get; set; }

    /// <summary>
    /// Cards a user moved, as JSON (node id to [columns, rows] away from the
    /// automatic position), or null when every card is placed automatically
    /// (ADR 0032).
    /// </summary>
    public string? LayoutJson { get; set; }

    /// <summary>Number of the current revision (ADR 0041); 0 until the first change of a workflow older than the history.</summary>
    public int Revision { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
