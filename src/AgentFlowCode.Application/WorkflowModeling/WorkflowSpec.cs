namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Structured (non-YAML) form of a workflow definition: the payload of the
/// graphical/structured editor. Round-trips through <see cref="WorkflowYamlWriter"/>
/// and <see cref="WorkflowYamlParser"/> without losing any semantic the
/// parser knows (see docs/adr/0002-declarative-yaml-format.md).
/// </summary>
public sealed record WorkflowSpec(
    string Id,
    string Title,
    string Description,
    string TriggerKind,
    string? InferenceDefault,
    IReadOnlyList<WorkflowNodeSpec> Nodes)
{
    /// <summary>Loop edges derived from the questions; the sequential order of Nodes is the remaining edges.</summary>
    public IReadOnlyList<WorkflowEdgeSpec> Edges =>
    [
        .. this.Nodes
            .Zip(this.Nodes.Skip(1))
            .Select(pair => new WorkflowEdgeSpec(pair.First.Id, pair.Second.Id, Label: null, IsLoop: false)),
        .. this.Nodes
            .Where(n => n.Question?.LoopChoice is not null && n.Question.LoopTarget is not null)
            .Select(n => new WorkflowEdgeSpec(n.Id, n.Question!.LoopTarget!, n.Question.LoopChoice, IsLoop: true)),
    ];
}

/// <summary>Structured form of one agent node.</summary>
public sealed record WorkflowNodeSpec(
    string Id,
    string Title,
    string AgentName,
    string Role,
    string Harness,
    string? Inference,
    QuestionNodeSpec? Question);

/// <summary>Structured form of a node's question (mode, choices and the optional review loop).</summary>
public sealed record QuestionNodeSpec(
    string Prompt,
    IReadOnlyList<string> Choices,
    string Default,
    string Mode,
    string? LoopChoice,
    string? LoopTarget,
    int MaxLoops);

/// <summary>An edge of the structured workflow (sequence edge or loop back edge).</summary>
public sealed record WorkflowEdgeSpec(string From, string To, string? Label, bool IsLoop);
