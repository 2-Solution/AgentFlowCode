namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Parsed agent declaration of a workflow action.
/// </summary>
public sealed record AgentSpec(string Name, string Role, string Harness, string? InferenceSystem = null);

/// <summary>
/// Parsed question declaration attached to a workflow action.
/// </summary>
public sealed record QuestionSpec(
    string Prompt,
    IReadOnlyList<string> Choices,
    string Default,
    string Mode,
    string? LoopChoice,
    string? LoopTarget,
    int MaxLoops);

/// <summary>
/// Parsed action of a workflow definition. The first slice supports the
/// MAF-style <c>InvokeAgent</c> action kind executed by stub agents.
/// </summary>
public sealed record WorkflowAction(
    string Kind,
    string Id,
    string Title,
    AgentSpec Agent,
    QuestionSpec? Question);

/// <summary>
/// Parsed trigger of a workflow definition.
/// </summary>
public sealed record WorkflowTrigger(string Kind);

/// <summary>
/// Validated, provider-neutral model of a declarative workflow definition.
/// <see cref="InferenceDefault"/> names the inference system agent nodes use
/// when the node itself names none (YAML <c>inference:</c> section).
/// </summary>
public sealed record WorkflowDefinitionModel(
    string Kind,
    string Id,
    string Title,
    string Description,
    WorkflowTrigger Trigger,
    string? InferenceDefault,
    IReadOnlyList<WorkflowAction> Actions)
{
    public WorkflowAction? FindAction(string id) =>
        this.Actions.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
}
