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

    /// <summary>Trigger of a workflow for a whole backlog; every other one works on one ticket (ADR 0046).</summary>
    public const string OnBacklog = "OnBacklog";

    public string TriggerKind { get; set; } = "OnTaskCreated";

    /// <summary>What starts it besides a person (ADR 0065).</summary>
    public IReadOnlyList<StartEvent> Events { get; set; } = [];

    /// <summary>Workflow-level <c>inference.default</c> binding, if any.</summary>
    public string? InferenceDefault { get; set; }

    public IReadOnlyList<WorkflowNodeSpec> Nodes { get; set; } = [];

    /// <summary>
    /// Loop edges and the sequential/fork edges derived from the structure:
    /// the sequential order of Nodes is the chain, a node with
    /// <see cref="WorkflowNodeSpec.Branches"/> forks into its branches and
    /// the branch tails fan in to the next node.
    /// </summary>
    public IReadOnlyList<WorkflowEdgeSpec> Edges => BuildEdges(this.Nodes);

    private static List<WorkflowEdgeSpec> BuildEdges(IReadOnlyList<WorkflowNodeSpec> nodes)
    {
        var edges = new List<WorkflowEdgeSpec>();
        var links = FlowLinks.Of([.. nodes.Select(n => new FlowLinks.Step(n.Id, n.Flow, n.System?.OnFailure, n.IsDecision, n.Question?.LoopTarget))]);
        foreach (var node in nodes)
        {
            foreach (var branch in node.Branches ?? [])
            {
                edges.Add(new WorkflowEdgeSpec(node.Id, branch[0].Id, null, false, WorkflowEdgeKind.Branch));
                edges.AddRange(branch.Zip(branch.Skip(1), (a, b) => new WorkflowEdgeSpec(a.Id, b.Id, null, false, WorkflowEdgeKind.Branch)));
            }

            // A parallel block goes on from the end of every branch.
            var ends = node.Branches?.Select(b => b[^1].Id).ToList() ?? [node.Id];
            foreach (var link in links.Where(l => l.From == node.Id && l.To is not null))
            {
                edges.AddRange(ends.Select(end => new WorkflowEdgeSpec(end, link.To!, link.Label, link.IsLoop, link.Kind switch
                {
                    FlowLinkKind.Case => WorkflowEdgeKind.Case,
                    FlowLinkKind.Failure => WorkflowEdgeKind.Failure,
                    FlowLinkKind.GiveUp => WorkflowEdgeKind.GiveUp,
                    _ => WorkflowEdgeKind.Next,
                }, node.Id, link.CaseIndex)));
            }
        }

        foreach (var node in nodes.Where(n => n.Question?.LoopChoice is not null && n.Question.LoopTarget is not null))
        {
            edges.Add(new WorkflowEdgeSpec(node.Id, node.Question!.LoopTarget!, node.Question.LoopChoice, IsLoop: true));
        }

        foreach (var branchNode in nodes.Where(n => n.Branches is not null).SelectMany(n => n.Branches!))
        {
            foreach (var member in branchNode.Where(m => m.Question?.LoopChoice is not null && m.Question.LoopTarget is not null))
            {
                edges.Add(new WorkflowEdgeSpec(member.Id, member.Question!.LoopTarget!, member.Question.LoopChoice, IsLoop: true));
            }
        }

        return edges;
    }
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

    /// <summary>What the agent may use; null for the default of its role (ADR 0035).</summary>
    public IReadOnlyList<string>? Tools { get; set; }

    /// <summary>How many implementers work at the same time, one per work package (ADR 0048).</summary>
    public int Parallel { get; set; } = 1;

    /// <summary>Set for a step of the system (ADR 0035).</summary>
    public SystemSpec? System { get; set; }

    /// <summary>Duties the workflow gives the agent, instead of those of its role (ADR 0042).</summary>
    public string? Instructions { get; set; }

    /// <summary>Where the run goes after this step (ADR 0042).</summary>
    public StepFlow Flow { get; set; } = new();

    /// <summary>Role of a step that picks the way on by facts.</summary>
    public const string DecisionRole = "decision";

    public bool IsDecision => this.Role == DecisionRole;

    /// <summary>
    /// Branches of a parallel fork node (ADR 0017): when set, this node is a
    /// <c>Parallel</c> block, has no agent of its own and each branch lists
    /// the agent nodes that run concurrently. Agent nodes never set it.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<WorkflowNodeSpec>>? Branches { get; set; }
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

    /// <summary>
    /// Recommended choice (ADR 0029); null when none is given. Only valid
    /// with choices — a free-text question has no choice to recommend.
    /// </summary>
    public string? Recommended { get; set; }

    /// <summary>
    /// True when the choice question can also be answered as free text
    /// (ADR 0029); the panel then shows an input beside the choices.
    /// </summary>
    public bool AllowFreeText { get; set; }

    /// <summary>
    /// True when the agent proposes the options and its recommendation itself
    /// (ADR 0029); declared choices then are the fallback.
    /// </summary>
    public bool AgentChoices { get; set; }

    /// <summary>True when the step decides by the findings of the reviews before it (ADR 0031).</summary>
    public bool ByFindings { get; set; }

    /// <summary>True when the loop needs the user's typed feedback (ADR 0031).</summary>
    public bool LoopFeedback { get; set; }

    /// <summary>True for a free-text question (no choices, ADR 0024).</summary>
    public bool IsFreeText => this.Choices.Count == 0;
}

public enum WorkflowEdgeKind
{
    Next,
    Case,
    Failure,
    GiveUp,

    /// <summary>The review loop of a question.</summary>
    Loop,

    /// <summary>Inside a parallel block; it goes with its steps.</summary>
    Branch,
}

/// <summary>An edge of the structured workflow (sequence edge or loop back edge).</summary>
/// <param name="Owner">The top-level step that holds the connection; differs from From behind a parallel block.</param>
/// <param name="CaseIndex">Which case of a decision.</param>
public sealed record WorkflowEdgeSpec(
    string From, string To, string? Label, bool IsLoop, WorkflowEdgeKind Kind = WorkflowEdgeKind.Loop, string? Owner = null, int CaseIndex = -1);
