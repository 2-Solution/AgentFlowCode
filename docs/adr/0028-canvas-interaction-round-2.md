# 0028 — Canvas interaction round 2: delta-driven wheel zoom and a page-claiming wheel listener (on Z.Blazor.Diagrams)

- Status: Accepted
- Date: 2027-01-01 (rewritten on the Z.Blazor.Diagrams canvas, ADR 0027)

## Context

Issue #16 (follow-up to #13, ADR 0026) reported three defects on the
deployed live run canvas, originally fixed on the hand-written canvas;
main has since replaced that canvas with Z.Blazor.Diagrams (ADR 0027),
so the fixes were re-applied on the library layer:

1. **Fit and Follow did nothing** — even after #13's fallback viewport.
   Browser evidence (Playwright against the deployed page): clicking the
   buttons sends the Blazor event and the server replies, but the content
   transform never changes — the viewport measurement never arrives from
   the page, so the camera operations run against a size they were told to
   ignore.
2. **Wheel zoom felt static** — Z.Blazor.Diagrams' `ZoomBehavior` applies
   a fixed `ScaleFactor` per wheel event and ignores the delta: Chrome
   trackpads report line-mode deltas of ~3, Firefox page-mode deltas —
   both feel frozen next to a mouse notch; the step also did not follow
   the scroll speed.
3. **Two-finger trackpad pinch zoomed the PAGE** — the library's wheel
   handler is a Blazor `@onwheel`, which the browser registers as
   passive: `preventDefault()` is impossible, so the browser zooms the
   document on top of the canvas for pinch and ctrl+wheel.

## Decision Drivers

- Both canvases (run view `RunGraph` and editor `WorkflowCanvas`) share
  one host (`FlowCanvasHost`), so one fix covers both — the copies of the
  old hand-written canvas had drifted.
- The camera math stays in `CanvasCamera` (pure, unit-tested); the
  pan/zoom is applied through the library's `Diagram.SetPan/SetZoom`
  (ADR 0027: no hand-written transforms).
- The page must never zoom from a canvas gesture.
- No new dependencies (same constraint as ADR 0014/0022/0025/0026/0027).

## Decision

### Fit/Follow never no-op

- The library measures its canvas itself (`ResizeObserver` +
  `getBoundingClientRect` in `DiagramCanvas.OnAfterRenderAsync`) and
  reports it through `Diagram.Container`/`ContainerChanged`; the host
  keeps that size and fits the graph the first time it is measured.
- The host additionally measures the viewport once in its own
  `OnAfterRenderAsync` (through the library's JS helper) when the library
  stayed silent, and re-fits whenever the graph arrives after the
  measurement (`OnParametersSet`) — the root causes of the original
  defect (measurement never arriving, init not wired) are both covered.
- Without any measurement the 960x540 fallback viewport is used
  (`CanvasCamera.Viewport`), so Fit/Follow always move the camera.

### Wheel zoom: normalized delta, proportional step, cursor anchor

- `CanvasCamera.NormalizeDeltaY` maps line mode (deltaMode 1, ~33 px per
  line) and page mode (deltaMode 2, ~100 px per page) to pixel units.
- `CanvasCamera.WheelZoomFactor` applies `WheelStepPer100Px` (1.1) per 100
  normalized px, proportionally and clamped to `MaxWheelNotchesPerEvent` (6)
  notches per event (fling clamp). Scroll down zooms out. *Corrected in issue
  #19:* the first version rounded to half steps and ignored deltas below
  25 px. Touchpads send only a few px per event, so pinch and slow scrolling
  did nothing once the listener kept the events from the library (ADR 0030).
- A pinch arrives as a wheel event with `ctrlKey`; it zooms at d3-zoom's rate
  (`PinchRate`, as in AgentFlow's canvas), at most half a doubling per event.
- The library's own zoom stays enabled (it anchors exactly at the
  cursor); the host accumulates the claimed wheel deltas and applies the
  proportional part on top, anchored at the latest cursor position
  (`FlowCanvasHost.OnCanvasWheel`, batched per renderer queue).
- The zoom buttons and the + / - keys keep the coarser `WheelStep` (1.2) per
  press and glide to the new scale in every canvas (issue #20); wheel, pinch
  and drag follow the hand without an animation.
- The listener sits on the parent of the canvas, so pinch and wheel also work
  while the question dialog covers the canvas; plain scrolling inside the
  dialog scrolls the dialog (issue #19).

### The page claims the wheel: `canvas-claims-wheel.js` (now `flow-canvas.js`, ADR 0030)

- The old `flowcanvas.js` approach is ported: a capture-phase,
  **non-passive** `wheel` listener (`{ capture: true, passive: false }`)
  that calls `preventDefault()` whenever the cursor is over a canvas
  (`.af-canvas-host`) — the page never zooms from a canvas gesture. The
  library's own (passive) handler is untouched and still runs on the
  bubble phase: capture listeners on the document always execute before
  target listeners.
- The listener is registered once on the document (not per canvas) and
  attached from `FlowCanvasHost.OnAfterRenderAsync` through a dynamic
  import; it reports each event once per wheel gesture to
  `OnCanvasWheel`. Detach runs on disposal.
- CSS: `touch-action: none` (library and host) plus
  `overscroll-behavior: contain` on `.flow-viewport` and
  `.canvas-surface`.

## Consequences

- `CanvasCamera`'s wheel math is pure and covered by
  `CanvasCameraWheelTests`; the claimed-wheel path through the host is
  covered by `RunGraphInteractionTests` (`OnCanvasWheel` moves the
  camera one step out, anchored at the cursor). The library's pointer
  pipeline cannot be dispatched under bUnit (ADR 0027 documents the gap).
- Trackpad users get a visible, delta-proportional step per gesture; the
  clamp keeps a huge fling from jumping the whole scale range.
- The page never zooms from a canvas gesture; without JavaScript the
  canvas renders with the identity camera and the fallback viewport
  (browser zoom stays possible there — accepted, the no-JS path is for
  rendering, not for gestures).
- The document-level listener is scoped to `.af-canvas-host` by
  hit-testing, so wheels elsewhere on the page keep their default.