# 0026 — Canvas interaction fixes: cursor-anchored zoom, per-node dragging, active-element animation

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #13 reported three regressions on the deployed live run canvas
(ADR 0025): the wheel zoom felt worse than the pre-#10 canvas, individual
process steps (node cards) could not be moved at all, and the currently
active element showed no animation while a run was live. Additionally the
Fit and Follow buttons did nothing in some conditions.

## Decision Drivers

- The camera math stays in `FlowCamera` (pure, unit-tested); the pointer
  interaction gets one shared, unit-testable state machine instead of
  per-component ad-hoc fields.
- Both canvases (run + editor) share the interaction: the user must not have
  to learn two gesture models.
- The active element must be visibly alive even when the state-based sweep
  does not render (progressive enhancement must not leave the operator with
  a dead-looking canvas).
- No new dependencies (same constraint as ADR 0014/0022/0025).

## Decision

### One pointer state machine (`CanvasPointerState`, Web/Services)

- A press on a **node card** starts a drag of THAT node: per-node layout
  offsets (content coordinates) keyed by node id, screen deltas divided by
  the camera scale. A press on the **background** pans the viewport; a node
  press never pans, even when the move bubbles up to the viewport handler.
- A gesture that travels farther than 4 px suppresses the click that follows
  it (moving a node must not also select/connect it); a tap does not.
- "Reset layout" (shown while any node was moved) drops all offsets and
  restores the shared `GraphLayout` positions; edges follow the offsets
  because they are computed from the positioned nodes.

### Wheel zoom: delta-driven step, cursor anchor

- The scroll delta drives the step: one standard notch (|deltaY| ≈ 100) is
  one `WheelStep` (1.1, gentler than the old 1.15); bigger deltas zoom
  farther (the step compounds). Scrolling up zooms in, down zooms out.
- The anchor is the cursor position measured from mouse moves. Blazor's
  `WheelEventArgs.OffsetX/OffsetY` are −1 on real wheel events (the
  attribute is not filled by the browser event pipeline), so they cannot be
  trusted; before the first mouse move the viewport center is the anchor.
- The same handlers serve both canvases.

### Fit/Follow without a viewport measurement

- The viewport size comes from `flowcanvas.js` (ResizeObserver + rAF). When
  it never arrives (no JavaScript, strict interop, a gone circuit), Fit and
  Follow previously did nothing. They now adopt a fallback viewport size
  (960x540) so the camera operations always have a viewport to work with.
- Auto-follow (camera centers on a new active node) keeps the identity
  camera until the first measurement — it must not jump to the fallback
  framing before the real size is known.

### Active-element animation

- The `is-active` marker is applied to the node whose id equals
  `ActiveNodeId` (unchanged), and now additionally carries its own
  animation: `@keyframes flow-active` (pulsing accent ring + elevation,
  1.6 s) layered over the state animation, so the active card is visibly
  alive even when the conic sweep does not render (browsers without
  `@property --sweep-angle`, or a state that is not running/waiting).
- Running nodes additionally carry `is-running`, waiting/paused nodes
  `is-waiting` — markers for the live animation classes independent of the
  `state-*` classes.

## Consequences

- `CanvasPointerState` is pure state and unit-tested; the components only
  translate DOM events into its calls (`RunGraphComponentTests`,
  `WorkflowCanvasComponentTests`, `CanvasPointerStateTests`).
- *Superseded by ADR 0032 (moves are saved with the workflow):*
  node positions are per-session UI state (like the camera): they are not
  persisted, and "Reset layout" always restores the deterministic shared
  layout — the SVG export and the graph model are untouched.
- The wheel step is gentler (1.1 per notch); users who scroll fast still
  cover the range quickly because the step compounds with the delta.