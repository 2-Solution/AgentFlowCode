namespace AgentFlowCode.Web.Tests;

using System.Text.RegularExpressions;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Services;
using Shouldly;
using Xunit;

/// <summary>
/// Regression tests for the layered graph layout (ADR 0017): node
/// positions are computed from the graph structure — longest-path layers
/// left to right, columns centered vertically — instead of a rigid grid.
/// Positions are asserted via the exported SVG transforms.
/// </summary>
public sealed class GraphSvgExporterTests
{
    [Fact]
    public void Export_LinearFlow_PlacesNodesLeftToRightInLayers()
    {
        var svg = Graph(
            [
                ("architect", "Architect"),
                ("implementer", "Implementer"),
                ("reviewer", "Reviewer"),
            ],
            [("architect", "implementer", null), ("implementer", "reviewer", null)]);

        var (ax, _) = PositionOf(svg, "Architect");
        var (ix, _) = PositionOf(svg, "Implementer");
        var (rx, _) = PositionOf(svg, "Reviewer");
        ax.ShouldBeLessThan(ix);
        ix.ShouldBeLessThan(rx);
        // One node per layer: all columns share the same (centered) row.
        PositionOf(svg, "Architect").Y.ShouldBe(PositionOf(svg, "Reviewer").Y);
    }

    [Fact]
    public void Export_ForkAndJoin_BranchesSideBySideAndJoinCentered()
    {
        var svg = Graph(
            [
                ("impl", "Implementer"),
                ("fork", "Review fork"),
                ("code-review", "Code review"),
                ("security-review", "Security review"),
                ("cons", "Consolidate"),
            ],
            [
                ("impl", "fork", null),
                ("fork", "code-review", null),
                ("fork", "security-review", null),
                ("code-review", "cons", null),
                ("security-review", "cons", null),
            ],
            ["fork"]);

        // The fork sits in its own layer, the two branch heads share the
        // next one side by side, and the join successor follows to the
        // right, vertically centered between its two predecessors.
        var (_, forkY) = PositionOf(svg, "Review fork");
        var (_, codeY) = PositionOf(svg, "Code review");
        var (_, securityY) = PositionOf(svg, "Security review");
        var (_, consY) = PositionOf(svg, "Consolidate");
        codeY.ShouldBeLessThan(securityY);
        // Single-node columns center vertically: the fork (one node) sits
        // midway between the two branch heads, the join successor centers
        // onto the same row as the fork.
        forkY.ShouldBe((codeY + securityY) / 2);
        consY.ShouldBe(forkY);
        consY.ShouldBeGreaterThan(codeY);
        consY.ShouldBeLessThan(securityY);
        PositionOf(svg, "Review fork").X.ShouldBeLessThan(PositionOf(svg, "Code review").X);
        PositionOf(svg, "Code review").X.ShouldBe(PositionOf(svg, "Security review").X);
        PositionOf(svg, "Consolidate").X.ShouldBeGreaterThan(PositionOf(svg, "Code review").X);
    }

    [Fact]
    public void Export_LoopBackEdge_DoesNotBreakTheLayeringAndRoutesAround()
    {
        var svg = Graph(
            [
                ("architect", "Architect"),
                ("implementer", "Implementer"),
                ("reviewer", "Reviewer"),
            ],
            [
                ("architect", "implementer", null),
                ("implementer", "reviewer", null),
                ("reviewer", "architect", "revise"),
            ]);

        // The loop back edge is ignored for ranking: the chain stays
        // left-to-right and the loop is routed around as a curved path.
        PositionOf(svg, "Architect").X.ShouldBeLessThan(PositionOf(svg, "Implementer").X);
        PositionOf(svg, "Implementer").X.ShouldBeLessThan(PositionOf(svg, "Reviewer").X);
        svg.ShouldContain("graph-edge-loop");
        svg.ShouldContain("revise");
    }

    private static string Graph(
        (string Id, string Title)[] nodes,
        (string From, string To, string? Label)[] edges,
        string[]? parallelIds = null)
    {
        return GraphSvgExporter.Export(new GraphDto(
            WorkflowId: "test",
            Title: "Test graph",
            Description: string.Empty,
            TriggerKind: "OnTaskCreated",
            Nodes: nodes.Select(n => new GraphNodeDto(
                n.Id, n.Title, "role", n.Id, "stub", false, "Completed",
                parallelIds?.Contains(n.Id) == true)).ToList(),
            Edges: edges.Select(e => new GraphEdgeDto(e.From, e.To, e.Label, e.Label is not null)).ToList(),
            Mermaid: string.Empty));
    }

    private static (int X, int Y) PositionOf(string svg, string title)
    {
        // Split the SVG into node groups and pick the one whose title
        // matches; the transform attribute carries the layout position.
        foreach (Match node in Regex.Matches(svg, "<g class=\"graph-node[^\"]*\" transform=\"translate\\((\\d+),(\\d+)\\)\">.*?</g>", RegexOptions.Singleline))
        {
            if (node.Value.Contains(title))
            {
                return (int.Parse(node.Groups[1].Value), int.Parse(node.Groups[2].Value));
            }
        }

        throw new ShouldAssertException($"node '{title}' not found in SVG");
    }
}
