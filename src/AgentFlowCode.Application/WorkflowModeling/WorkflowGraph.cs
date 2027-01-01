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
    bool IsFreeTextQuestion = false);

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
    int MaxLoops)
{
    /// <summary>True when the question expects a typed answer (no choices, ADR 0024).</summary>
    public bool IsFreeText => this.Choices.Count == 0;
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
