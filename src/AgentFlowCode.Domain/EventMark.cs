namespace AgentFlowCode.Domain;

/// <summary>Up to where an event of a workflow was looked at in a project (ADR 0065).</summary>
public sealed class EventMark
{
    /// <summary>Workflow, project and a print of the event with its filters.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>A moment, or what was there, by its id.</summary>
    public string Value { get; set; } = string.Empty;
}
