namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Raised when a workflow YAML definition is missing, malformed or semantically invalid.
/// </summary>
public sealed class WorkflowParseException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public WorkflowParseException(IReadOnlyList<string> errors)
        : base("Workflow definition is invalid: " + string.Join(" | ", errors))
    {
        this.Errors = errors;
    }
}
