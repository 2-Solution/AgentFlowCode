namespace AgentFlowCode.Web.Tests;

using System.Globalization;
using System.Text.RegularExpressions;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.WorkflowModeling;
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

    [Fact]
    public void Export_SampleWorkflow_NoEdgeRunsThroughANodeBox()
    {
        // The built-in AgentFlow default workflow: the seeded sample with
        // the parallel fork, the join fan-in and two declared loops.
        var svg = GraphSvgExporter.Export(SampleGraph());

        AssertEdgesAvoidForeignNodes(svg);
    }

    [Fact]
    public void Export_SyntheticForkAndJoin_NoEdgeRunsThroughANodeBox()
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

        AssertEdgesAvoidForeignNodes(svg);
    }

    [Fact]
    public void Export_SkipLevelEdgeOverAFullColumn_DetoursAroundTheBlockingNodes()
    {
        // A→C spans two layers; the middle row of the middle column is
        // occupied, so no smooth curve fits and the edge must detour.
        var svg = Graph(
            [
                ("a", "A"),
                ("x1", "X1"),
                ("x2", "X2"),
                ("b", "B"),
                ("c", "C"),
            ],
            [
                ("a", "x1", null),
                ("a", "x2", null),
                ("x1", "b", null),
                ("x2", "b", null),
                ("b", "c", null),
                ("a", "c", null),
            ]);

        AssertEdgesAvoidForeignNodes(svg);
        // The skip-level edge leaves the smooth corridor and becomes an
        // orthogonal detour path.
        svg.ShouldContain("L");
    }

    [Fact]
    public void Export_MultipleEdgesBetweenSameLayerPair_SpreadPortsAndKeepApart()
    {
        var svg = Graph(
            [
                ("a", "A"),
                ("b", "B"),
                ("c", "C"),
                ("d", "D"),
            ],
            [
                ("a", "c", null),
                ("a", "d", null),
                ("b", "c", null),
                ("b", "d", null),
            ]);

        AssertEdgesAvoidForeignNodes(svg);
        AssertNoOverlappingEdges(svg);

        // The two edges leaving A fan out from distinct ports on A's right
        // edge, and the two edges entering C arrive at distinct ports on
        // C's left edge — per-edge vertical offsets instead of one shared
        // trunk.
        var departures = EdgePolylines(svg)
            .Where(p => p[0].X == 200)
            .Select(p => p[0].Y)
            .ToList();
        departures.Count.ShouldBe(4);
        departures.Distinct().Count().ShouldBe(4);
        var arrivals = EdgePolylines(svg)
            .Where(p => p[^1].X == 460)
            .Select(p => p[^1].Y)
            .ToList();
        arrivals.Distinct().Count().ShouldBe(arrivals.Count);
    }

    /// <summary>No two edges may share a positive-length piece of line.</summary>
    private static void AssertNoOverlappingEdges(string svg)
    {
        var edges = EdgePolylines(svg);
        for (var i = 0; i < edges.Count; i++)
        {
            for (var j = i + 1; j < edges.Count; j++)
            {
                foreach (var a in SegmentList(edges[i]))
                {
                    foreach (var b in SegmentList(edges[j]))
                    {
                        CollinearOverlap(a, b).ShouldBeFalse(
                            $"edges {i} and {j} overlap on segment ({a.A.X},{a.A.Y})->({a.B.X},{a.B.Y})");
                    }
                }
            }
        }
    }

    private static List<((double X, double Y) A, (double X, double Y) B)> SegmentList(List<(double X, double Y)> polyline)
    {
        var segments = new List<((double, double), (double, double))>();
        for (var i = 0; i < polyline.Count - 1; i++)
        {
            segments.Add((polyline[i], polyline[i + 1]));
        }

        return segments;
    }

    private static bool CollinearOverlap(
        ((double X, double Y) A, (double X, double Y) B) a,
        ((double X, double Y) A, (double X, double Y) B) b)
    {
        var (ax1, ay1) = a.A;
        var (ax2, ay2) = a.B;
        var (bx1, by1) = b.A;
        var (bx2, by2) = b.B;
        var crossA1 = (bx2 - bx1) * (ay1 - by1) - (by2 - by1) * (ax1 - bx1);
        var crossA2 = (bx2 - bx1) * (ay2 - by1) - (by2 - by1) * (ax2 - bx1);
        if (Math.Abs(crossA1) > 0.01 || Math.Abs(crossA2) > 0.01)
        {
            return false;
        }

        // Collinear: overlap with positive length on the longer axis.
        return Math.Abs(ax2 - ax1) >= Math.Abs(ay2 - ay1)
            ? Math.Min(ax2, bx2) - Math.Max(ax1, bx1) > 0.5
            : Math.Min(ay2, by2) - Math.Max(ay1, by1) > 0.5;
    }

    [Fact]
    public void Export_LongSequentialChain_StaysOneRowAndNeverWraps()
    {
        // Issue #10: long sequences grow to the right, they never wrap into
        // a second row — pan/zoom keeps the chain reachable.
        var nodes = Enumerable.Range(1, 8).Select(i => (Id: $"step-{i}", Title: $"Step {i}")).ToArray();
        var edges = Enumerable.Range(1, 7)
            .Select(i => ($"step-{i}", $"step-{i + 1}", (string?)null))
            .ToArray();

        var svg = Graph(nodes, edges);

        var positions = nodes.Select(n => PositionOf(svg, n.Title)).ToList();
        positions.Select(p => p.Y).Distinct().Count().ShouldBe(1);
        positions.Zip(positions.Skip(1), (a, b) => a.X < b.X).All(x => x).ShouldBeTrue();
    }

    [Fact]
    public void Export_SevenSequentialActions_EachSitsInItsOwnColumn()
    {
        // > 6 sequential actions: every action advances one column; no two
        // nodes share a position and the chain width grows linearly.
        var nodes = Enumerable.Range(1, 8).Select(i => (Id: $"s{i}", Title: $"S{i}")).ToArray();
        var edges = Enumerable.Range(1, 7)
            .Select(i => ($"s{i}", $"s{i + 1}", (string?)null))
            .ToArray();

        var svg = Graph(nodes, edges);

        var positions = nodes.Select(n => PositionOf(svg, n.Title)).ToList();
        positions.Select(p => p.X).Distinct().Count().ShouldBe(8);
        positions.Zip(positions.Skip(1), (a, b) => a.X < b.X).All(x => x).ShouldBeTrue();
        // Consecutive columns are exactly one ColumnGap apart (260).
        for (var i = 1; i < positions.Count; i++)
        {
            (positions[i].X - positions[i - 1].X).ShouldBe(260);
        }
    }

    [Fact]
    public void Export_SampleWorkflow_NoTwoNodeBoxesOverlap()
    {
        // Geometric no-overlap rule: every node box is disjoint from every
        // other node box (with a margin for the shared border stroke).
        var svg = GraphSvgExporter.Export(SampleGraph());
        var rects = NodeRects(svg);
        rects.Count.ShouldBeGreaterThan(1);
        for (var i = 0; i < rects.Count; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                var a = Inflate(rects[i], -1);
                var b = Inflate(rects[j], -1);
                var disjoint = a.Right <= b.Left || b.Right <= a.Left || a.Bottom <= b.Top || b.Bottom <= a.Top;
                disjoint.ShouldBeTrue($"node boxes {rects[i]} and {rects[j]} overlap");
            }
        }
    }

    [Fact]
    public void Export_IsDeterministic()
    {
        // The marker id carries a random GUID (two graphs on one page must
        // not share marker ids); everything else — layout and routing —
        // must be identical between runs.
        var first = Normalize(GraphSvgExporter.Export(SampleGraph()));
        var second = Normalize(GraphSvgExporter.Export(SampleGraph()));
        first.ShouldBe(second);
    }

    /// <summary>The seeded AgentFlow default workflow (fork, join, loops) as the API delivers it.</summary>
    private static GraphDto SampleGraph()
    {
        var model = new WorkflowYamlParser().Parse(SampleWorkflows.AgentFlowDefault);
        return RunMapper.ToGraphDto(WorkflowGraphBuilder.Build(model));
    }

    private static string Normalize(string svg) =>
        Regex.Replace(svg, "graph-arrow-[0-9a-f]{32}", "graph-arrow-MARKER");

    /// <summary>
    /// Parses every edge out of the SVG (straight lines and paths — cubic
    /// loop arcs are flattened by sampling) and asserts that no edge
    /// segment enters a node rectangle the edge does not start or end on.
    /// </summary>
    private static void AssertEdgesAvoidForeignNodes(string svg)
    {
        var rects = NodeRects(svg);
        rects.Count.ShouldBeGreaterThan(0);
        var edges = EdgePolylines(svg);
        edges.Count.ShouldBeGreaterThan(0);
        foreach (var edge in edges)
        {
            edge.Count.ShouldBeGreaterThan(1);
            var allowed = new HashSet<int>();
            for (var i = 0; i < rects.Count; i++)
            {
                if (Inside(Inflate(rects[i], 2), edge[0]) || Inside(Inflate(rects[i], 2), edge[^1]))
                {
                    allowed.Add(i);
                }
            }

            for (var i = 0; i < rects.Count; i++)
            {
                if (allowed.Contains(i))
                {
                    continue;
                }

                var box = Inflate(rects[i], 1);
                for (var s = 0; s < edge.Count - 1; s++)
                {
                    SegmentHitsBox(edge[s], edge[s + 1], box).ShouldBeFalse(
                        $"edge segment ({edge[s].X},{edge[s].Y})->({edge[s + 1].X},{edge[s + 1].Y}) " +
                        $"runs through node rect {rects[i]}");
                }
            }
        }
    }

    private static List<(double Left, double Top, double Right, double Bottom)> NodeRects(string svg)
    {
        var rects = new List<(double, double, double, double)>();
        foreach (Match node in Regex.Matches(svg, "<g class=\"graph-node[^\"]*\" transform=\"translate\\((\\d+),(\\d+)\\)\">"))
        {
            var left = double.Parse(node.Groups[1].Value, CultureInfo.InvariantCulture);
            var top = double.Parse(node.Groups[2].Value, CultureInfo.InvariantCulture);
            rects.Add((left, top, left + 180, top + 74));
        }

        return rects;
    }

    /// <summary>Edge polylines: straight lines directly, paths flattened (cubics sampled).</summary>
    private static List<List<(double X, double Y)>> EdgePolylines(string svg)
    {
        var polylines = new List<List<(double, double)>>();
        foreach (Match line in Regex.Matches(
            svg, @"<line class=""graph-edge"" x1=""([^""]+)"" y1=""([^""]+)"" x2=""([^""]+)"" y2=""([^""]+)"""))
        {
            polylines.Add(
            [
                (Num(line.Groups[1].Value), Num(line.Groups[2].Value)),
                (Num(line.Groups[3].Value), Num(line.Groups[4].Value)),
            ]);
        }

        foreach (Match path in Regex.Matches(svg, @"<path class=""graph-edge[^""]*"" d=""([^""]+)"""))
        {
            polylines.Add(FlattenPath(path.Groups[1].Value));
        }

        return polylines;
    }

    private static List<(double X, double Y)> FlattenPath(string d)
    {
        var points = new List<(double X, double Y)>();
        foreach (Match command in Regex.Matches(d, @"([MLC])((?:\s*-?\d+(?:\.\d+)?,-?\d+(?:\.\d+)?)+)"))
        {
            var coordinates = Regex.Matches(command.Groups[2].Value, @"-?\d+(?:\.\d+)?,-?\d+(?:\.\d+)?")
                .Select(m =>
                {
                    var parts = m.Value.Split(',');
                    return (X: Num(parts[0]), Y: Num(parts[1]));
                })
                .ToList();
            switch (command.Groups[1].Value)
            {
                case "M":
                case "L":
                    points.AddRange(coordinates);
                    break;
                case "C":
                    // Cubic bezier: control1, control2, end — flatten by sampling.
                    if (points.Count == 0 || coordinates.Count != 3)
                    {
                        throw new ShouldAssertException($"unexpected path data '{d}'");
                    }

                    var (p0, p3) = (points[^1], coordinates[2]);
                    for (var s = 1; s <= 48; s++)
                    {
                        var t = s / 48.0;
                        var u = 1 - t;
                        var x = (u * u * u * p0.X) + (3 * u * u * t * coordinates[0].X)
                            + (3 * u * t * t * coordinates[1].X) + (t * t * t * p3.X);
                        var y = (u * u * u * p0.Y) + (3 * u * u * t * coordinates[0].Y)
                            + (3 * u * t * t * coordinates[1].Y) + (t * t * t * p3.Y);
                        points.Add((x, y));
                    }

                    break;
            }
        }

        return points;
    }

    private static double Num(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    private static (double Left, double Top, double Right, double Bottom) Inflate(
        (double Left, double Top, double Right, double Bottom) box, double margin) =>
        (box.Left - margin, box.Top - margin, box.Right + margin, box.Bottom + margin);

    private static bool Inside(
        (double Left, double Top, double Right, double Bottom) box, (double X, double Y) point) =>
        point.X > box.Left && point.X < box.Right && point.Y > box.Top && point.Y < box.Bottom;

    /// <summary>Liang-Barsky segment/box intersection.</summary>
    private static bool SegmentHitsBox(
        (double X, double Y) a, (double X, double Y) b,
        (double Left, double Top, double Right, double Bottom) box)
    {
        var tMin = 0.0;
        var tMax = 1.0;
        var delta = new[] { b.X - a.X, b.Y - a.Y };
        var start = new[] { a.X, a.Y };
        var min = new[] { box.Left, box.Top };
        var max = new[] { box.Right, box.Bottom };
        for (var axis = 0; axis < 2; axis++)
        {
            if (Math.Abs(delta[axis]) < 1e-9)
            {
                if (start[axis] < min[axis] || start[axis] > max[axis])
                {
                    return false;
                }
            }
            else
            {
                var t1 = (min[axis] - start[axis]) / delta[axis];
                var t2 = (max[axis] - start[axis]) / delta[axis];
                if (t1 > t2)
                {
                    (t1, t2) = (t2, t1);
                }

                tMin = Math.Max(tMin, t1);
                tMax = Math.Min(tMax, t2);
                if (tMin > tMax)
                {
                    return false;
                }
            }
        }

        return true;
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
