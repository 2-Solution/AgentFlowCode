namespace AgentFlowCode.Domain;

/// <summary>One state of a step type somebody made (ADR 0066). It never changes: a workflow names the version it uses.</summary>
public sealed class StepTypeVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The id in the file; unique for all projects.</summary>
    public string Key { get; set; } = string.Empty;

    public int Number { get; set; }

    /// <summary>The project it is for; null for all. The newest version says it for the type.</summary>
    public Guid? ProjectId { get; set; }

    public string Yaml { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string? CreatedBy { get; set; }
}
