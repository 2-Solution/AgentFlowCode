namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Parsed agent declaration of a workflow action.
/// </summary>
public sealed record AgentSpec(string Name, string Role, string Harness, string? InferenceSystem = null,
    IReadOnlyList<string>? Tools = null, string? Instructions = null, int Parallel = 1);

/// <summary>
/// Parsed question declaration attached to a workflow action.
/// </summary>
/// <param name="Prompt">The question text.</param>
/// <param name="Choices">Declared answers; empty for a free-text question (ADR 0024).</param>
/// <param name="Default">Default choice (auto mode / max loops reached).</param>
/// <param name="Mode">auto | ask | pause (ADR 0007).</param>
/// <param name="LoopChoice">Choice that triggers the review loop.</param>
/// <param name="LoopTarget">Node the loop returns to.</param>
/// <param name="MaxLoops">Loop cap.</param>
/// <param name="Recommended">
/// Choice the agent recommends (ADR 0029, YAML <c>question.recommended</c>):
/// only meaningful with choices, optional, validated to be a declared choice;
/// null when no recommendation is given.
/// </param>
/// <param name="AllowFreeText">
/// True when a choice question can still be answered as free text (ADR 0029,
/// YAML <c>question.freeText: true</c>): the question panel offers an input
/// beside the choices and the answer endpoint accepts typed text.
/// </param>
public sealed record QuestionSpec(
    string Prompt,
    IReadOnlyList<string> Choices,
    string Default,
    string Mode,
    string? LoopChoice,
    string? LoopTarget,
    int MaxLoops,
    string? Recommended = null,
    bool AllowFreeText = false,
    /// <summary>True when the agent proposes the options itself (ADR 0029).</summary>
    bool AgentChoices = false,
    /// <summary>True when the step decides by the findings of the reviews before it (ADR 0031).</summary>
    bool ByFindings = false,
    /// <summary>True when the loop needs the user's typed feedback (ADR 0031).</summary>
    bool LoopFeedback = false)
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

    /// <summary>Set for a step the system does itself, without an agent (ADR 0035).</summary>
    public SystemSpec? System { get; init; }

    /// <summary>Where the run goes after this step (ADR 0042).</summary>
    public StepFlow Flow { get; init; } = new();

    public bool IsDecision => this.Agent?.Role == WorkflowNodeSpec.DecisionRole;
}

/// <summary>
/// Parsed trigger of a workflow definition.
/// </summary>
public sealed record WorkflowTrigger(string Kind)
{
    /// <summary>What starts it besides a person (ADR 0065).</summary>
    public IReadOnlyList<StartEvent> Events { get; init; } = [];
}

/// <summary>
/// Validated, provider-neutral model of a declarative workflow definition.
/// <see cref="InferenceDefault"/> names the inference server agent nodes use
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
