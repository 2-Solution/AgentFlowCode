namespace AgentFlowCode.Web.Services.Graph;

/// <summary>One edge of the graph input, as the diagram factory sees it.</summary>
/// <param name="From">Source node id.</param>
/// <param name="To">Target node id.</param>
/// <param name="IsLoop">Declared loop edge (drawn dashed amber).</param>
/// <param name="Label">Optional edge label (loop labels carry text).</param>
/// <param name="Live">True while work visibly flows through the edge.</param>
/// <param name="ClearOnClick">True when clicking the edge asks the canvas to remove it (editor loop edges).</param>
public sealed record CanvasEdge(
    string From,
    string To,
    bool IsLoop,
    string? Label,
    bool Live = false,
    bool ClearOnClick = false);

/// <summary>
/// The edge input of <see cref="CanvasDiagramFactory.Build"/>: the edges
/// with their per-edge classification (loop, live, clickable) already
/// resolved by the caller from its own model (run DTOs or workflow spec).
/// </summary>
/// <param name="Edges">The graph's edges in declaration order.</param>
public sealed record CanvasEdgeInput(IReadOnlyList<CanvasEdge> Edges);