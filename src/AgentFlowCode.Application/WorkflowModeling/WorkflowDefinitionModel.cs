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
    int MaxLoops)
{
    /// <summary>
    /// True for a free-text question (ADR 0024): no choices are declared, so
    /// the user types an answer instead of picking one.
    /// </summary>
    public bool IsFreeText => this.Choices.Count == 0;
}

/// <summary>
/// Parsed action of a workflow definition. The two action kinds are the
/// sequential <c>InvokeAgent</c> and the parallel fork block (ADR 0002,
/// ADR 0018): a parallel action carries <see cref="Branches"/> and no agent,
/// every other action carries an <see cref="Agent"/> and optional question.
/// </summary>
public sealed record WorkflowAction(
    string Kind,
    string Id,
    string Title,
    AgentSpec? Agent,
    QuestionSpec? Question,
    IReadOnlyList<IReadOnlyList<WorkflowAction>>? Branches = null)
{
    /// <summary>True when this action is a parallel fork block.</summary>
    public bool IsParallel => this.Branches is not null;
}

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
