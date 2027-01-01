namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Structured (non-YAML) form of a workflow definition: the payload of the
/// structured editor (UI forms and API). The properties are mutable so the
/// editor can bind forms directly to the spec; saving re-validates it.
/// Round-trips through <see cref="WorkflowYamlWriter"/> and
/// <see cref="WorkflowYamlParser"/> without losing any semantic the parser
/// knows (see docs/adr/0002-declarative-yaml-format.md).
/// </summary>
public sealed record WorkflowSpec
{
    public WorkflowSpec()
    {
    }

    public WorkflowSpec(
        string id, string title, string description, string triggerKind,
        string? inferenceDefault, IReadOnlyList<WorkflowNodeSpec> nodes)
    {
        Id = id;
        Title = title;
        Description = description;
        TriggerKind = triggerKind;
        InferenceDefault = inferenceDefault;
        Nodes = nodes;
    }

    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string TriggerKind { get; set; } = "OnTaskCreated";

    /// <summary>Workflow-level <c>inference.default</c> binding, if any.</summary>
    public string? InferenceDefault { get; set; }

    public IReadOnlyList<WorkflowNodeSpec> Nodes { get; set; } = [];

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
public sealed record WorkflowNodeSpec
{
    public WorkflowNodeSpec()
    {
    }

    public WorkflowNodeSpec(
        string id, string title, string agentName, string role, string harness,
        string? inference, QuestionNodeSpec? question)
    {
        Id = id;
        Title = title;
        AgentName = agentName;
        Role = role;
        Harness = harness;
        Inference = inference;
        Question = question;
    }

    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string AgentName { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    public string Harness { get; set; } = string.Empty;

    /// <summary>Per-node inference-system binding, overrides the workflow default.</summary>
    public string? Inference { get; set; }

    public QuestionNodeSpec? Question { get; set; }
}

/// <summary>Structured form of a node's question (mode, choices and the optional review loop).</summary>
public sealed record QuestionNodeSpec
{
    public QuestionNodeSpec()
    {
    }

    public QuestionNodeSpec(
        string prompt, IReadOnlyList<string> choices, string defaultChoice, string mode,
        string? loopChoice, string? loopTarget, int maxLoops)
    {
        Prompt = prompt;
        Choices = choices;
        Default = defaultChoice;
        Mode = mode;
        LoopChoice = loopChoice;
        LoopTarget = loopTarget;
        MaxLoops = maxLoops;
    }

    public string Prompt { get; set; } = string.Empty;

    public IReadOnlyList<string> Choices { get; set; } = [];

    public string Default { get; set; } = string.Empty;

    public string Mode { get; set; } = "ask";

    public string? LoopChoice { get; set; }

    public string? LoopTarget { get; set; }

    public int MaxLoops { get; set; } = 1;
}

/// <summary>An edge of the structured workflow (sequence edge or loop back edge).</summary>
public sealed record WorkflowEdgeSpec(string From, string To, string? Label, bool IsLoop);
