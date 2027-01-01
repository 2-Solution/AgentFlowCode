using Blazor.Diagrams;
using Blazor.Diagrams.Core;
using Blazor.Diagrams.Core.Anchors;
using Blazor.Diagrams.Core.Geometry;
using Blazor.Diagrams.Core.Models;
using Blazor.Diagrams.Core.Models.Base;
using Blazor.Diagrams.Components;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Services;
using AgentFlowCode.Web.Components.Shared;

namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// A workflow node on an interactive canvas (ADR 0027): a Z.Blazor.Diagrams
/// <see cref="NodeModel"/> carrying the card content, so the diagram layer
/// (pan, zoom, fit, node dragging) is the library's and the card itself is
/// our own widget rendering <see cref="Data"/>.
/// </summary>
public class CanvasNodeModel : NodeModel
{
    public CanvasNodeModel(string id, NodeCard data, Point? position = null)
        : base(id, position)
    {
        Title = data.Title;
        Data = data;
        Size = new Size(GraphLayout.NodeWidth, GraphLayout.NodeHeight);
        ControlledSize = true; // our fixed 180x74 geometry; never resized from the DOM
    }

    /// <summary>The card content the widget renders (title, state, meta, marks).</summary>
    public NodeCard Data { get; }

    /// <summary>
    /// Editor canvas: true for top-level spec nodes (the card gets the
    /// remove button); parallel-branch members and unknown ids get none.
    /// </summary>
    public bool Removable { get; set; }

    /// <summary>
    /// Editor canvas: node id of the loop edge's source when this node is
    /// the loop's target — the card then offers "Remove the loop edge".
    /// </summary>
    public string? LoopFrom { get; set; }

    /// <summary>Key of the step type, for the icon (ADR 0037).</summary>
    public string? StepType { get; set; }

    /// <summary>Editor canvas: types to offer behind this step while it is the chosen one.</summary>
    public IReadOnlyList<StepType> Next { get; set; } = [];

    /// <summary>Editor canvas: the step type being dragged does not belong behind this step.</summary>
    public bool Dimmed { get; set; }

    /// <summary>The browser measured another height; <paramref name="before"/> is the old one.</summary>
    public virtual void OnHeightChanged(double before)
    {
    }
}

/// <summary>
/// A workflow edge on an interactive canvas (ADR 0027). The path comes
/// entirely from the <see cref="WorkflowPathGenerator"/>; the model only
/// carries the link's identity, styling state and click behavior.
/// </summary>
public sealed class CanvasLinkModel : LinkModel
{
    public CanvasLinkModel(Anchor source, Anchor target)
        : base(source, target)
    {
    }

    /// <summary>Stable graph edge key (rebuild diffing, test hooks).</summary>
    public string? EdgeKey { get; set; }

    /// <summary>True for loop/back edges (dashed amber, ADR 0025).</summary>
    public bool IsLoop { get; set; }

    /// <summary>True while work visibly flows through the edge (live run).</summary>
    public bool IsLive { get; set; }

    /// <summary>True when a click chooses the edge (editor canvas).</summary>
    public bool ClearOnClick { get; set; }

    /// <summary>The edge is the chosen one.</summary>
    public bool IsChosen { get; set; }

    /// <summary>Node id the edge starts at (set by the factory).</summary>
    public string? From { get; set; }

    /// <summary>Node id the edge ends at (set by the factory).</summary>
    public string? To { get; set; }
}

/// <summary>
/// Builds the canvas diagrams (ADR 0027): the diagram layer comes from
/// Z.Blazor.Diagrams, the nodes and links are our custom models/widgets so
/// the GraphLayout geometry and the ADR 0025 visuals survive the migration.
/// </summary>
public static class CanvasDiagramFactory
{
    /// <summary>
    /// Creates a <see cref="BlazorDiagram"/> configured for our canvases:
    /// zoom 0.1–2.5 with the wheel (the library's cursor-anchored zoom),
    /// panning and node dragging from the library defaults, no grid and no
    /// virtualization (the graphs are small and virtualization would hide
    /// nodes the camera follow just centered — ADR 0027, known gaps). The
    /// node/link/label widgets are the library defaults per type: the run
    /// canvas renders them as-is, the editor canvas replaces the node widget
    /// with its own card.
    /// </summary>
    public static BlazorDiagram CreateDiagram()
    {
        var options = new Blazor.Diagrams.Options.BlazorDiagramOptions
        {
            AllowMultiSelection = false,
            AllowPanning = true,
        };
        options.Zoom.Enabled = false; // FlowCanvasHost zooms by the wheel delta (ADR 0028)
        options.Zoom.Minimum = CanvasCamera.MinScale;
        options.Zoom.Maximum = CanvasCamera.MaxScale;
        options.Zoom.ScaleFactor = CanvasCamera.WheelStep;

        var diagram = new BlazorDiagram(options);
        diagram.RegisterComponent<CanvasLinkModel, CanvasLinkWidget>();
        diagram.RegisterComponent<LinkLabelModel, CanvasLinkLabelWidget>();
        return diagram;
    }

    /// <summary>
    /// Builds a diagram from a <see cref="GraphLayout.Result"/>: one node
    /// per layout position and one link per edge, routed by the shared
    /// <see cref="WorkflowPathGenerator"/> (middle of the sides, issue #21).
    /// Node identity is the graph id; the optional drag offset keeps
    /// operator-dragged positions across rebuilds.
    /// </summary>
    /// <param name="layout">The shared layered layout.</param>
    /// <param name="cardOf">The card for one node id.</param>
    /// <param name="edges">The classified edges.</param>
    /// <param name="nodeOf">
    /// Optional per-node customization (editor canvas: selection, remove
    /// button, loop clear); null leaves every node default.
    /// </param>
    /// <param name="offsets">Operator-dragged node offsets (id → position).</param>
    public static BlazorDiagram Build(
        GraphLayout.Result layout,
        Func<string, NodeCard> cardOf,
        CanvasEdgeInput edges,
        Action<CanvasNodeModel>? nodeOf = null,
        IReadOnlyDictionary<string, Point>? offsets = null)
    {
        var diagram = CreateDiagram();
        foreach (var (id, position) in layout.Positions)
        {
            var at = offsets is not null && offsets.TryGetValue(id, out var dragged)
                ? dragged
                : new Point(position.Left, position.Top);
            var model = new CanvasNodeModel(id, cardOf(id), at);
            nodeOf?.Invoke(model);
            diagram.Nodes.Add(model);
        }

        var byId = diagram.Nodes.OfType<CanvasNodeModel>().ToDictionary(n => n.Id);
        foreach (var edge in edges.Edges)
        {
            if (!byId.TryGetValue(edge.From, out var source) || !byId.TryGetValue(edge.To, out var target))
            {
                continue;
            }

            var link = new CanvasLinkModel(new WorkflowAnchor(source, isSource: true), new WorkflowAnchor(target, isSource: false))
            {
                EdgeKey = edge.Key ?? EdgeKey(edge.From, edge.To, edge.IsLoop),
                IsLoop = edge.IsLoop,
                IsLive = edge.Live,
                ClearOnClick = edge.ClearOnClick,
                From = edge.From,
                To = edge.To,
                PathGenerator = new WorkflowPathGenerator(),
                Color = LinkColor(edge),
            };
            link.TargetMarker = LinkMarker.Arrow;
            if (!string.IsNullOrWhiteSpace(edge.Label))
            {
                link.AddLabel(edge.Label, 0.5);
            }

            diagram.Links.Add(link);
        }

        return diagram;
    }

    /// <summary>
    /// The edge color per state: loop edges amber (--status-waiting), live
    /// edges the running blue (--status-running), everything else the muted
    /// text color — the same palette the ADR 0025 arrow markers used.
    /// </summary>
    internal static string LinkColor(CanvasEdge edge) =>
        edge.IsLoop ? "var(--status-waiting)" : edge.Live ? "var(--status-running)" : "var(--text-muted)";

    /// <summary>Stable link key for a graph edge.</summary>
    public static string EdgeKey(string from, string to, bool isLoop) =>
        from == to ? $"{from}→{to}#self" : isLoop ? $"{from}→{to}#loop" : $"{from}→{to}";
}