# 0027 — All canvases on Z.Blazor.Diagrams

- Status: Accepted
- Date: 2027-01-01

## Context

The live run canvas, the workflow editor canvas and the workflow preview
dialog all render the same directed graph three times over three
hand-written implementations of the interaction layer: camera transform,
wheel/pinch zoom, node dragging, panning, fit and follow. ADR 0025 built
this layer from scratch (plain Blazor, CSS transforms, a few dozen lines
of camera math); ADR 0026 then patched its worst interaction defects
(cursor-anchored zoom, per-node dragging, a shared pointer state machine)
on the deployed canvas.

Issue #14 showed the approach does not converge. Even after ADR 0026 the
hand-written canvas still had: zoom that is not anchored correctly on the
cursor, node dragging that fights the background pan, Fit and Follow
buttons that stay dead when the viewport measurement from `flowcanvas.js`
never arrives, and a two-finger gesture that zooms the graph *and*
additionally zooms the whole page (the browser's pinch-zoom is not
suppressed). Each defect is a symptom of the same cause: we maintain, in
application code, the gesture and viewport layer that mature canvas
libraries already solve.

The reference product (AgentFlow) renders its canvas with Vue Flow, which
is not usable in a Blazor Server app without embedding a separate Vue SPA.

## Decision Drivers

- One interaction layer for all three canvases (run, editor, preview):
  the operator must not learn three gesture models, and a fix must land once
- Zoom anchored on the cursor, node dragging, Fit/Follow and touch gestures
  must work out of the box and be actively maintained
- Blazor Server native: no separate SPA, no iframe, no second routing model
- The visual language stays ours (ADR 0009): node rendering must be
  customizable, not a library-default theme
- Minimal JavaScript surface (the app already needs a small amount for
  the library, but no hand-written interop of our own)

## Decision

All canvas representations — the live run canvas, the workflow editor and
the preview dialog — use **Z.Blazor.Diagrams 3.0.4.1** (MIT license,
Blazor-Server-native, custom HTML nodes + SVG links, minimal JS) instead of
the hand-written canvas of ADR 0025.

- Nodes are rendered as custom HTML node cards (`NodeCard`, run/editor
  variants) through the library's node widget; links as SVG with our own
  link widget (`CanvasLinkWidget`) so edge routing and the edge animation
  keep the ADR 0009/0022 look.
- `FlowCanvasHost` (Web/Components/Shared) owns the shared diagram setup —
  zoom/pan/selection behavior, viewport events — so all three canvases
  share one interaction layer.
- The mappers in `Services/Graph/*` translate the graph model into
  diagram nodes/links; `GraphLayout` still computes the deterministic
  positions.

### Alternatives considered

- **Vue Flow** (AgentFlow's choice): the strongest fit feature-wise, but it
  requires a Vue SPA — either embedding a second frontend (own routing,
  own auth path, SignalR client duplication) or an iframe island. Rejected
  for a Blazor Server app.
- **GoJS**: commercial license (per-developer fees), and its JavaScript API
  would mean the same SPA/iframe problem as Vue Flow on top of a cost
  center. Rejected.
- **Staying hand-written** (ADR 0025/0026): no new dependency, and ADR 0026
  demonstrably improved the canvas — but after that round the interaction
  defects listed above (zoom anchoring, node drag, dead Fit/Follow, pinch
  zooming the page; see ADR 0026 and issue #16) remained. The gesture layer
  is not our product; maintaining it ourselves has a repeating defect tax.
  Rejected.

### Kept from ADR 0025

- `GraphLayout` — the shared deterministic no-wrap layout (positions feed
  both the canvas and the SVG export)
- `GraphSvgExporter` — the server-side SVG export is untouched by the
  rendering swap
- The ADR 0025 token animations (active-element sweep/animation, edge
  motion) are re-applied through the library's node/link widgets

### Known gaps

- bUnit coverage is limited to the pure mapping code (`Services/Graph/*`):
  the diagram library needs a real DOM, so component rendering is not
  covered by bUnit
- The virtualization behavior of the library and its interplay with camera
  follow (viewport keeps centering on the active node while off-screen
  nodes are virtualized) is verified **manually only** — not covered by
  automated tests

## Consequences

- `FlowCamera`, `CanvasPointerState` and `wwwroot/js/flowcanvas.js` are
  deleted together with their tests; the library provides camera, pointer
  state and viewport measurement
- The Web project gains one package (`Z.Blazor.Diagrams` 3.0.4.1; ADR 0030 says why not 3.0.5); the
  library's own JS is included, our hand-written canvas interop is not
- Interaction fixes (issue #16 class defects) now come from the library and
  its versions instead of from our gesture code
- Node/link appearance must be maintained as custom widgets — the visual
  language (ADR 0009) is applied by us, and library upgrades must be
  checked against the widget API
- ADR 0025 and 0026 remain the historical record of the hand-written
  canvas; where they conflict with this ADR, this ADR wins