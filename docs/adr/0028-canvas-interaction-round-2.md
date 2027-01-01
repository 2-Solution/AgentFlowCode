# 0028 — Canvas interaction round 2: one camera controller, delta-normalized wheel zoom, page-claiming wheel listener

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #16 (follow-up to #13, ADR 0026) reported three defects on the
deployed live run canvas:

1. **Fit and Follow did nothing** — even after #13's fallback viewport.
   Browser evidence (Playwright against the deployed page): clicking the
   buttons sends the Blazor event and the server replies, but the content
   transform never changes — the viewport measurement (`OnViewport`) never
   arrives from the page, so the camera operations run against a size they
   were told to ignore; the deployed build also predates #13's fallback.
2. **Wheel zoom felt static** — one notch changed the scale by the old
   `WheelStep` 1.1, and trackpads (Chrome reports line-mode deltas of ~3,
   Firefox page-mode deltas) produced almost no visible step; the anchor was
   measured from the camera of the last *render*, so consecutive events in
   one frame anchored on a stale camera.
3. **Two-finger trackpad pinch zoomed the PAGE** — the wheel handler was a
   passive Blazor `@onwheel`; the browser zoomed the document as well.

## Decision Drivers

- Both canvases (run view `RunGraph` and editor `WorkflowCanvas`) must
  behave identically — the copies drifted (stale anchor, silent no-ops).
- The camera math stays in `FlowCamera` (pure, unit-tested) and the
  interaction state stays in `CanvasPointerState` (ADR 0026).
- The page must never zoom from a canvas gesture; the canvas must keep
  working without JavaScript (progressive enhancement).
- No new dependencies (same constraint as ADR 0014/0022/0025/0026).

## Decision

### One camera session: `CanvasCameraController` (Web/Services)

- Both canvases share one controller that owns the camera, the viewport
  measurement (`IsMeasured`, fallback 960x540) and the operations
  `ZoomAt` / `ZoomByButton` / `FitTo` / `CenterOn` / `PanBy`. The components
  only translate DOM/JS events into its calls.
- Fit/Follow/zoom **never** depend on the measurement: without it the
  fallback viewport is used, so the buttons are never silent no-ops.

### Wheel zoom: normalized delta, notch grid, current-camera anchor

- `NormalizeDeltaY` maps line mode (deltaMode 1, Chrome trackpads: 3 px per
  line) and page mode (deltaMode 2, Firefox trackpads) to pixel units
  (3 px per line, 100 px per page); `NotchesFromDelta` converts to notches
  (|deltaY| = 100 → one notch), rounds to a 0.5-notch grid and clamps per
  event (±6 notches).
- `WheelStep` is 1.2 per notch (agreed range 1.15–1.25); scrolling up zooms
  in, down zooms out; the step compounds across events.
- The anchor is computed from the **current** camera (`ZoomViewportAt` /
  `FlowCamera.ZoomAbout`), not from the rendered frame — two wheel events
  before a render still anchor exactly on the cursor.
- `@onwheel` stays as the no-JavaScript fallback; the JS listener normally
  claims the wheel first.

### The canvas claims the wheel: non-passive listener in `flowcanvas.js`

- `initFlowCanvas` registers a capture-phase, **non-passive** `wheel`
  listener (`{ passive: false }`) on the viewport and calls
  `preventDefault()` — this stops the page zoom for two-finger pinch and
  ctrl+wheel — then reports the event to .NET (`OnCanvasWheel` with the
  real cursor position and delta mode) via `InvokeAsync`.
- `initFlowCanvas` returns a `{ dispose }` handle and disposes any earlier
  registration on the same element; the components call it from
  `OnAfterRenderAsync` and dispose on detach.
- CSS: `touch-action: none` (already present) plus
  `overscroll-behavior: contain` on `.flow-viewport` and `.canvas-surface`.

## Consequences

- `CanvasCameraController` is pure state and unit-tested
  (`CanvasCameraControllerTests`); the canvas interaction is covered by
  bUnit tests that drive both the Blazor events and the JS-invokable
  methods (`RunGraphInteractionTests`, `WorkflowCanvasInteractionTests`).
- The wheel step is bigger (1.2 vs 1.1) and the delta modes are normalized,
  so trackpad users get a visible step per gesture; the clamp keeps a huge
  fling from jumping the whole scale range.
- The page never zooms from a canvas gesture; browsers without JavaScript
  keep the `@onwheel` fallback (page zoom still possible there — accepted,
  because the fallback exists for no-JS rendering, not for gestures).
- ADR 0027 (Z.Blazor.Diagrams) rewrites the canvas library; this controller
  and the pointer state are the interaction layer those components must
  keep calling (merge note: rebase this branch on the Z.Blazor.Diagrams
  canvas before merging).