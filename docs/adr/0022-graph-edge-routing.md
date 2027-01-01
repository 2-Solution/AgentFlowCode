# 0022 — Graph SVG edge routing without overlaps

- Status: Accepted
- Date: 2027-01-01

## Context

The graph view (`GraphSvgExporter`) laid out nodes in a layered layout but
drew every forward edge as one straight line. With fan-out/fan-in (parallel
review forks), skip-level edges and loops, edges crossed node boxes and ran
along each other, making the graph unreadable — issue #8.

## Decision Drivers

- No dependencies: the Web project renders plain SVG; a layout library is
  not warranted for one diagram type
- Deterministic: the same graph always produces the same SVG (pinned by
  test), so diffs in reviews stay meaningful
- Edges must not run through node boxes or along other edges wherever
  avoidable; back edges and loops keep their curved around-the-graph shape

## Decision

`GraphSvgExporter` routes each edge individually:

- **Forward edges** leave the source's right edge and enter the target's
  left edge. A straight segment is used when it is clear. Otherwise the
  edge takes a smooth mid-x curve (cubic bezier with both control points on
  the corridor axis) through a free corridor between the two columns; the
  candidate mid-x positions are the corridor center plus per-edge spread
  offsets, ordered by distance to the ideal midpoint and by the edge's
  spread slot. The candidate with the fewest edge crossings wins; a
  collision-free candidate is preferred over every colliding one. If no
  corridor works, a fallback orthogonal detour walks right, jogs around
  blocking boxes and approaches the target from the corridor before it.
- **Ports:** multiple edges leaving one node (fan-out) and multiple edges
  entering one node (fan-in) are spread over distinct ports on the node
  edge, symmetrically around the node's vertical center.
- **Loops and back edges** arc over the top of the graph with a fixed arc
  profile, lifted until the arc clears every other node box. Lifting needs
  room above the topmost row: the layout computes the required headroom
  first and shifts all node positions down accordingly (the viewBox grows).
- Crossings between edges are detected on the sampled geometry with the
  Liang-Barsky segment/box intersection and a strict proper-crossing test
  (endpoint touches do not count). Determinism is kept by stable ordering
  and tie-breaking everywhere (ports, corridors, detour direction).

The routing geometry lives in the exporter; the canvas editor (ADR 0014)
keeps its own straight-edge visual, which reflects the model rather than
the layout.

## Consequences

- The SVG never shows an edge crossing a node box it is not attached to,
  and edges of the same layer pair keep apart — both pinned by tests that
  parse the emitted SVG and check rectangle intersections.
- More nodes make collision checks O(edges x boxes x samples); graphs at
  workflow scale (tens of nodes) stay well inside interactive latency.
- The headroom shift changes the viewBox height only when loop/back edges
  actually need to climb above the top row.

## Validation

- `tests/AgentFlowCode.Web.Tests/GraphSvgExporterTests.cs`: sample
  workflow, synthetic fork/join graph, skip-level detour, spread ports,
  determinism — edges must avoid foreign node rectangles (parsed from the
  emitted SVG).
