# 0025 — Live run canvas: one graph per view, layered no-wrap layout, camera follow

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #10 reported that the run view showed the same workflow twice — the
server-side SVG graph and, below it, a stack of node cards carrying the same
statuses — and that long workflow sequences wrapped onto new rows in the
canvas, breaking the reading order. The editor canvas had the same wrap
problem in its grid layout (`PerRow = 3`). Meanwhile the reference product
(AgentFlow) demonstrates the pattern this UI should follow: **one canvas per
view that follows the work** — the camera centers on the currently running
node, statuses update live, edges show motion while work flows, and the user
never has to scroll manually during a run.

## Decision Drivers

- One graph per view: a second rendering of the same graph is duplication,
  not information
- The run view is the primary canvas (operator decision): during a run the
  camera must follow the active node stage to stage without user interaction
- Long sequences never wrap: the layout direction must be deterministic and
  readable, and both the interactive canvas and the SVG export must agree
- No external graph/zoom libraries (same constraint as ADR 0014 and 0022):
  plain Blazor, CSS transforms and a few dozen lines of camera math
- The visual language is *inspired by* AgentFlow, re-implemented with our
  design tokens (ADR 0009) — no asset or stylesheet copying

## Decision

### One graph per view

- `WorkflowDetail` no longer renders a `RunGraph` duplicate below the
  editor; the graph is the canvas editor's and the preview dialog's job.
- The run view folds the node-card stack into the graph itself: `RunGraph`
  (the run canvas) renders HTML node cards positioned by the shared layout,
  carrying title, state badge, agent/role/harness, question chip and the
  node-run details (iteration, output, error). `RunDetail` renders exactly
  one graph; the separate "Nodes" card is gone.

### Layout: left-to-right, never wraps

- A shared `GraphLayout` (Web/Services) computes the layered layout once and
  is consumed by the SVG exporter (ADR 0022), the run canvas and the editor
  canvas, so every view of a workflow shows the same geometry.
- Ranks come from a longest-path layering over the acyclic edge set
  (declared loop edges and DFS back edges excluded); each rank becomes one
  **column**, columns run left to right, and a column's nodes stack
  top-to-bottom, centered vertically.
- **A long sequential chain simply extends to the right — it never wraps.**
  Top-to-bottom wrapping was rejected: it breaks the reading order (the eye
  expects "next step to the right") and hides the difference between a
  sequential chain and parallel branches. Parallel branches are the only
  thing that grows downward (they are separate columns members), which keeps
  the two structures visually distinct. Reachability of wide graphs is the
  camera's job (fit + follow + pan), not the layout's.
- Node geometry is shared: 180x74 px boxes (one `ColumnGap` of 260 px
  between columns, 120 px rows). The editor canvas keeps its 74 px chrome;
  the SVG export uses the same box.

### Zoom, pan and the live camera

- `FlowCamera` (Web/Services) is pure camera math — scale/translate with
  fit-to-view, follow-center, cursor-anchored zoom, pan, and the CSS
  transform string (invariant culture). No dependencies, fully unit tested.
- The camera is applied as a CSS `transform: translate() scale()` on the
  canvas content layer; node cards and edges live inside that layer.
- During a run (`RunState` Running/WaitingForUser/Paused):
  - **first viewport measurement** frames the whole graph (fit);
  - **`ActiveNodeId` changes** (run events arrive over the existing SignalR
    channel, ADR 0006) re-center the camera on the active node at follow
    scale with a 0.6 s eased transition — the camera follows the run from
    stage to stage (implementer -> reviews -> fix loop) without user
    interaction;
  - **state changes** re-render the node in its new state color live;
  - **edges whose source completed or is running** carry an animated dash
    (`flow-live`) so work visibly flows through the edge;
  - running/waiting nodes pulse or sweep (below); failed nodes pulse red;
  - a drag or wheel gesture cancels the automatic transition until the next
    state change.
- Manual controls remain for the editor and for users who want to look
  around: +/− buttons, Fit, Follow (run view only), wheel zoom anchored at
  the cursor, drag to pan, and keyboard (+, −, arrows, 0 = fit, A = focus
  active) on the focusable viewport.
- Viewport size comes from a small ES module (`js/flowcanvas.js`,
  ResizeObserver + rAF) that reports back via `DotNetObjectReference`.
  **Without JavaScript the canvas keeps its identity transform** — the graph
  still renders, only fit/follow is unavailable. This is a deliberate,
  documented amendment of the "no JavaScript" heritage of ADR 0004: the
  server-rendered SVG export path is untouched and still works without JS.

### AgentFlow-inspired visual language (re-implemented, not copied)

Extracted from the live AgentFlow app (screenshots, light theme) and its
source styles, re-expressed with our tokens:

| Property | AgentFlow (source/live) | Ours |
| --- | --- | --- |
| Canvas ground | dotted grid (18 px gap, 2.5 px dots) over a panel color with a soft top glow | same pattern via `--canvas-ground`, `--canvas-dot`, `--canvas-glow` tokens (dark + light) |
| Node card | 262 px card, 1.5 px border, elevation shadow | 180x74 card (shared layout geometry), 1.5 px border, elevation |
| Running border | rotating conic-gradient sweep (2.4 s linear) on a transparent border | same technique with `--sweep-1..3` tokens and `@keyframes flow-sweep` |
| Waiting border | same conic sweep, amber palette | same with `--sweep-3`/`--sweep-wait` |
| Waiting/failed pulse | box-shadow pulse 1.6 s ease-in-out | `@keyframes flow-pulse` with `--pulse-wait`/`--pulse-fail` |
| Completed | colored border, flat | `--status-completed` border |
| Pending | dashed border, muted, no elevation | same |
| Edge motion | dash animation 7/11, 0.85 s linear, offset −36 px, drop-shadow glow | `@keyframes flow-dash` with identical values, colors from `--flow-mid`/`--flow-light` |
| Reduced motion | all motion gated | `prefers-reduced-motion` disables every animation and the camera transition |

Matched from live screenshots (light theme, signed-in app): the dotted-grid
paper ground, node-card anatomy (title + agent line, state pill), curved
edges with arrowheads, canvas control buttons, completed/edge coloring.
Derived from AgentFlow source CSS (the live dark theme could not be captured
during the session): the conic-sweep running/waiting borders, the edge-flow
dash parameters and glow, the pulse keyframes and the dark palette values —
all re-expressed as our token names, never copied verbatim.

## Consequences

- The run view shows one graph; statuses and node details live inside the
  graph nodes, so there is exactly one place to look during a run.
- The exporter, the run canvas and the editor canvas cannot drift apart
  geometrically — they share `GraphLayout` (pinned by tests on both sides).
- Camera behavior is testable without a browser (`FlowCameraTests`), and the
  JS dependency is optional by construction (graceful identity fallback,
  pinned by the strict-interop bUnit tests).
- More code in the Web layer (camera, layout, canvas module); the Web project
  stays free of graph libraries, consistent with ADR 0014/0022.
- The visual language depends on `@property --sweep-angle` for the conic
  sweep; browsers without `@property` support show a static conic border —
  an acceptable progressive enhancement (the state is still conveyed by the
  text badge).