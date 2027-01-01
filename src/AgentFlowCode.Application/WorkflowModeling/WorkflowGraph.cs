namespace AgentFlowCode.Application.WorkflowModeling;

using AgentFlowCode.Domain;

/// <summary>
/// A node of the renderable workflow graph: one agent action, or the fork
/// node of a parallel block (ADR 0017).
/// </summary>
public sealed record WorkflowGraphNode(
    string Id,
    string Title,
    string Role,
    string AgentName,
    string Harness,
    bool HasQuestion,
    bool IsParallel = false,
    /// <summary>True when the node's question expects a typed answer (ADR 0024).</summary>
    bool IsFreeTextQuestion = false,
    /// <summary>
    /// True when the node's choice question also accepts a typed answer
    /// (ADR 0029, YAML <c>question.freeText: true</c>).
    /// </summary>
    bool AllowsFreeText = false,
    /// <summary>True when the step asks only if it has to: open points or unresolved findings (ADR 0031).</summary>
    bool AsksOnlyIfNeeded = false);

/// <summary>
/// An edge of the renderable workflow graph.
/// </summary>
public sealed record WorkflowGraphEdge(string From, string To, string? Label, bool IsLoop);

/// <summary>
/// The question metadata attached to a node, exposed for the UI.
/// </summary>
public sealed record WorkflowGraphQuestion(
    string NodeId,
    string Prompt,
    IReadOnlyList<string> Choices,
    string DefaultChoice,
    QuestionMode Mode,
    string? LoopChoice,
    string? LoopTarget,
    int MaxLoops,
    /// <summary>Choice the agent recommends, or null (ADR 0029).</summary>
    string? RecommendedChoice = null,
    /// <summary>True when the choice question also accepts typed free text (ADR 0029).</summary>
    bool AllowFreeText = false,
    /// <summary>True when the agent proposes the options itself (ADR 0029).</summary>
    bool AgentChoices = false,
    /// <summary>True when the step decides by the review findings (ADR 0031).</summary>
    bool ByFindings = false,
    /// <summary>True when the loop needs the user's typed feedback (ADR 0031).</summary>
    bool LoopFeedback = false)
{
    /// <summary>True when the question expects a typed answer (no choices, ADR 0024).</summary>
    public bool IsFreeText => this.Choices.Count == 0;

    /// <summary>True when the user may answer with typed text (free text or the fallback, ADR 0029).</summary>
    public bool AcceptsFreeText => this.IsFreeText || this.AllowFreeText;
}

/// <summary>
/// Renderable graph model of a workflow definition: nodes, edges and questions.
/// This is what the UI draws and what the loader validates.
/// </summary>
public sealed record WorkflowGraph(
    string Id,
    string Title,
    string Description,
    string TriggerKind,
    IReadOnlyList<WorkflowGraphNode> Nodes,
    IReadOnlyList<WorkflowGraphEdge> Edges,
    IReadOnlyList<WorkflowGraphQuestion> Questions)
{
    public WorkflowGraphNode? FindNode(string id) =>
        this.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));

    public WorkflowGraphQuestion? FindQuestion(string nodeId) =>
        this.Questions.FirstOrDefault(q => string.Equals(q.NodeId, nodeId, StringComparison.OrdinalIgnoreCase));
}
