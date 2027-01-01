using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services.Graph;
using Blazor.Diagrams;
using Blazor.Diagrams.Core.Geometry;
using Blazor.Diagrams.Core.Models;

namespace AgentFlowCode.Web.Services.RunView;

/// <summary>A card of the run canvas. The card content changes in place while the run goes on.</summary>
public sealed class RunNodeModel : CanvasNodeModel
{
    public const double CardWidth = 262;
    public const double EstimatedHeight = 190;

    private readonly (double X, double Middle) automatic;

    /// <param name="card">The card.</param>
    /// <param name="automatic">Left edge and middle of the automatic position.</param>
    public RunNodeModel(RunCard card, (double X, double Middle) automatic)
        : base(card.Id, NodeCard.Empty(card.Title), new Point(automatic.X, automatic.Middle - (EstimatedHeight / 2)))
    {
        this.automatic = automatic;
        this.Card = card;
        this.Size = new Size(CardWidth, EstimatedHeight);
    }

    public RunCard Card { get; set; }

    public double Middle => this.Position.Y + ((this.Size?.Height ?? EstimatedHeight) / 2);

    /// <summary>How far the card was moved, in columns and rows (ADR 0032).</summary>
    public double[] Offset =>
    [
        Math.Round((this.Position.X - this.automatic.X) / RunCanvasGraph.ColumnPitch, 3),
        Math.Round((this.Middle - this.automatic.Middle) / RunCanvasGraph.RowPitch, 3),
    ];

    /// <summary>Puts the card at an offset from its automatic position; [0, 0] is automatic.</summary>
    public void Place(double[] offset) => this.SetPosition(
        this.automatic.X + (offset[0] * RunCanvasGraph.ColumnPitch),
        this.automatic.Middle + (offset[1] * RunCanvasGraph.RowPitch) - ((this.Size?.Height ?? EstimatedHeight) / 2));

    /// <summary>The middle stays where it is, so a row keeps its line while cards grow.</summary>
    public override void OnHeightChanged(double before) =>
        this.SetPosition(this.Position.X, this.Position.Y + ((before - this.Size!.Height) / 2));
}

/// <summary>An edge of the run canvas with its current look.</summary>
public sealed class RunLinkModel(RunNodeModel source, RunNodeModel target, RunEdge edge) : LinkModel(source, target)
{
    public RunNodeModel From { get; } = source;

    public RunNodeModel To { get; } = target;

    public RunEdge Edge { get; } = edge;

    public bool Flows { get; set; }

    public bool Done { get; set; }

    public Baton? Baton { get; set; }

    /// <summary>Height of a loop's level run, above every card it passes.</summary>
    public Func<double> LoopTop { get; set; } = () => 0;
}

/// <summary>Callbacks of the card buttons; cascaded by the run canvas.</summary>
public sealed class RunCardActions
{
    public Func<string, Task> ShowDetails { get; set; } = _ => Task.CompletedTask;

    public Func<string, string, Task> Answer { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Opens the text field for an answer in words.</summary>
    public Func<string, Task> Write { get; set; } = _ => Task.CompletedTask;
}

/// <summary>Creates the run canvas diagram (Z.Blazor.Diagrams, ADR 0027).</summary>
public static class RunDiagramFactory
{
    private const double LoopLift = 60;

    public static BlazorDiagram Build(
        IReadOnlyList<RunCard> cards,
        IReadOnlyList<RunEdge> edges,
        IReadOnlyDictionary<string, (double X, double Y)> positions)
    {
        var diagram = CanvasDiagramFactory.CreateDiagram();
        diagram.RegisterComponent<RunNodeModel, RunNodeWidget>();
        diagram.RegisterComponent<RunLinkModel, RunLinkWidget>();

        var nodes = new Dictionary<string, RunNodeModel>();
        foreach (var card in cards)
        {
            nodes[card.Id] = new RunNodeModel(card, positions.GetValueOrDefault(card.Id));
            diagram.Nodes.Add(nodes[card.Id]);
        }

        foreach (var edge in edges)
        {
            if (nodes.TryGetValue(edge.From, out var from) && nodes.TryGetValue(edge.To, out var to))
            {
                diagram.Links.Add(new RunLinkModel(from, to, edge) { LoopTop = () => LoopTop(from, to, nodes.Values) });
            }
        }

        return diagram;
    }

    private static double LoopTop(RunNodeModel from, RunNodeModel to, IEnumerable<RunNodeModel> nodes)
    {
        var left = Math.Min(from.Position.X, to.Position.X);
        var right = Math.Max(from.Position.X, to.Position.X);
        return nodes.Where(n => n.Position.X >= left && n.Position.X <= right).Min(n => n.Position.Y) - LoopLift;
    }
}
