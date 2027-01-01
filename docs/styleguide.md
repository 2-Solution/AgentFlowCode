# AgentFlowCode styleguide

The visual language of the Blazor web app. Every component uses the design
tokens defined in `src/AgentFlowCode.Web/wwwroot/app.css`; do not hard-code
colors or spacing in components.

## Typography

- Font stack: `Inter`, then the system UI stack (`-apple-system`, `Segoe UI`,
  `Roboto`, sans-serif); Inter is used when installed or served locally, the
  system stack otherwise.
- Base size 14 px on `body`; headings scale 18–22 px, weight 600.
- Section labels: 12 px, uppercase, letter-spacing 0.06 em, muted color.
- Monospace (`ui-monospace`, `Cascadia Code`, monospace) for agent names,
  harnesses and the event log.

## Color

Dark is the default theme; a light variant follows `prefers-color-scheme:
light` unless `[data-theme="dark"]` is set on the root element.

| Token (dark) | Value | Use |
|---|---|---|
| `--bg` | `#0f0f13` | page background |
| `--surface` | `#1a1a1f` | cards, panels |
| `--surface-raised` | `#232329` | inputs, hover surfaces |
| `--border` | `#2e2e36` | 1 px borders everywhere |
| `--text` | `#e8e8ea` | primary text |
| `--text-muted` | `#9a9aa3` | secondary text, labels |

Light variant: `--bg #f4f2ec`, `--surface #ffffff`, `--surface-raised
#faf9f5`, `--border #e0dccf`, `--text #1c1c1e`, `--text-muted #6e6e76`.

## Accent

One accent only, used for actions and the active graph node.

- `--accent`: `#c6f04a` (lime)
- `--accent-hover`: `#d6f56f`
- `--accent-soft`: `rgba(198, 241, 74, 0.14)` — selected rows, focus tint
- `--accent-glow`: `0 0 12px rgba(198, 241, 74, 0.35)` — active node glow
- Primary button text: `#101008` (near black on lime)

## Status semantics

| Token | Value | Meaning |
|---|---|---|
| `--status-completed` | `#3fb950` | node or run finished successfully |
| `--status-waiting` | `#d29922` | waiting for the user (question, pause) |
| `--status-running` | `#58a6ff` | node currently executing |
| `--status-failed` | `#f85149` | node or run failed |
| `--status-pending` | `#6e7681` | not started yet |

Badges are pills with a status dot (`::before`), text in the status color on
a 12 % alpha background of the same color. Node cards use the status color as
border color. The waiting state additionally pulses (see "Graph view").
Never encode status by color alone: the badge always carries the state text
as well.

## Shape and spacing

- Radii: 8 px cards, 6 px inputs and buttons, 999 px badges.
- Spacing scale: 4 / 8 / 12 / 16 / 24 px.
- Page container: max 1200 px, 24 px side padding.
- Cards: `--surface` background, 1 px `--border`, 8 px padding.

## Components

- `.btn` — 6 px radius, border, muted text; `.btn-primary` — lime background,
  near-black text, hover `--accent-hover`.
- `.badge` — status pill (see above), 12 px text.
- `.af-table` — 10 px cell padding, uppercase muted header, row hover with
  `--accent-soft`.
- `.af-input` — `--surface-raised` background, 6 px radius, focus ring in
  `--accent`.
- `.conn-dot` — connection status dot for external sources (issue #7): an
  8 px `--radius-pill` mark plus the state text (`connected`,
  `misconfigured`, `unreachable`, `http_<code>`, `not checked`). Classes
  `conn-dot-connected` (mark `--status-completed`), `conn-dot-failed`
  (mark `--status-failed`) and `conn-dot-unchecked` (mark `--status-pending`).
  The text next to the dot keeps the status from being color-only.
- `.section-disclosure` — create/edit form that renders only after a
  "New …" button was clicked (toggle right-aligned above the form,
  "Close" collapses it again; no content renders while closed).
- `.question-modal` — surface panel with amber (`--status-waiting`) border;
  the first choice button is the primary one. A free-text question (ADR
  0024, `RunQuestionPanel`) renders an `af-input` answer field plus a
  primary submit button in `.question-answer` (input flexes, submit stays
  a control). In the run view the panel additionally carries
  `.run-question-overlay` (issue #15): it anchors bottom-right
  (absolute, `--space-4` insets, max-width 380 px, `max-height` 70 % with
  internal scroll, compact typography) over the canvas container
  (`.run-canvas-overlay`, `position: relative`) instead of pushing the
  graph down; below 900 px it falls back to the stacked flow under the
  canvas. No entrance animation, so `prefers-reduced-motion` is not
  engaged.
- **Question recommendation** (ADR 0029): the recommended answer the agent
  states is shown twice — a `.question-recommendation` line under the prompt
  ("The agent recommends: **\<choice\>**", muted text, the choice in
  `--accent`) and on the choice button itself: the button text carries the
  suffix "(recommended)" plus the `is-recommended` class (1 px `--accent`
  ring), so the marker is never color-only. A choice question with the
  free-text fallback renders the `.question-answer` row (input + non-primary
  "Send answer") below the choices.
- `.event-log` — monospace, muted timestamps, one line per run event. In
  the run view the log sits in a secondary, collapsible `.events-card`
  (issue #15): a header row with a small toggle, the list closed by
  default and capped at 240 px.
- **Sidebar navigation** (ADR 0017, styled in `MainLayout.razor.css`) — a
  left `af-sidebar` (surface background, border, 240 px) with the logo +
  "AgentFlowCode" wordmark, one inline-SVG icon per `NavLink`
  (`--text-muted`, `--accent-soft` + `--accent-text` when active) and a
  footer with the version and a collapse toggle. From 768 px the toggle
  collapses the sidebar to a 72 px icon rail (labels hidden, `title`
  tooltips); below 768 px the sidebar is an off-canvas drawer behind a
  hamburger button, with a `--overlay` backdrop. The logo is the same
  three-node flow motif everywhere: muted source/branch nodes, one
  `--accent` target with glow.

## Version display

The application version shown in the sidebar footer (and the mobile drawer)
comes from the `InformationalVersion` of the Web assembly — `<Version>` in
`src/AgentFlowCode.Web/AgentFlowCode.Web.csproj` is the single place to
bump it; `AgentFlowCode.AppVersion` reads it (build metadata after `+` is
stripped) and the footer renders `v<AppVersion.Value>`.

## Graph view

- **One graph per view** (ADR 0025): the workflow detail page shows the
  editor canvas, the run view shows the live run canvas — never a duplicate
  graph or node-card stack beside it.
- The export/preview path renders server-side as SVG inside `.graph-svg` —
  no JavaScript and no external script dependency (see `GraphSvgExporter`).
- The run canvas and the editor canvas (`.flow-view`, `.canvas-surface`)
  share the AgentFlow-inspired visual language (ADR 0025): a dotted-grid
  paper ground with a soft top glow (`--canvas-ground`, `--canvas-dot`,
  `--canvas-glow`), HTML node cards (180x74, shared `GraphLayout`
  geometry) over an SVG edge layer, all inside the Z.Blazor.Diagrams
  camera transform (ADR 0027).
- Node state colors come from the status tokens above, applied through the
  `state-<status>` CSS classes: completed/failed get the status border,
  pending gets a dashed muted border without elevation, running and waiting
  get a rotating conic-gradient border sweep (`@keyframes flow-sweep`,
  2.4 s linear, `--sweep-1..3` / `--sweep-wait`).
- During a live run: the active node carries `is-active` — a pulsing accent
  ring plus elevation (`@keyframes flow-active`, 1.6 s, `--accent-glow` /
  `--accent-soft`) layered over the state animation, so the currently active
  card is always visibly alive (ADR 0026); running nodes glow
  (`--pulse-run`), waiting/paused and failed nodes pulse
  (`@keyframes flow-pulse`, 1.6 s, `--pulse-wait` / `--pulse-fail`); edges
  whose source is completed or running carry `flow-live` — an animated dash
  (`@keyframes flow-dash`, 7/11 dash, 0.85 s linear, offset −36 px) with a
  soft glow (`--flow-mid`, `--flow-light`). The camera follows the active
  node (0.6 s eased transition); drag/wheel cancels it. All motion is gated
  by `prefers-reduced-motion`.
- Interaction (ADR 0026, ADR 0028): node cards are individually draggable
  (grab cursor, no text selection); the viewport pans only from background
  presses; a drag suppresses the click that follows it; "Reset layout"
  (shown while any node was moved) restores the shared layout; wheel zoom
  is anchored at the cursor and its step follows the normalized scroll
  delta (`WheelStepPer100Px` per 100 px on a 0.5-step grid, ADR 0028). The
  canvas claims pinch and ctrl+wheel (`touch-action: none`,
  `overscroll-behavior: contain`, non-passive capture listener in
  `canvas-claims-wheel.js`) so the page itself never zooms; Fit/Follow
  always move the camera (library/container measurement, first-render JS
  fallback, else the 960x540 fallback viewport).
- Status is never color-only: every node carries the state as a text badge.

## Token list

Authoritative definitions live in `src/AgentFlowCode.Web/wwwroot/app.css`;
these names must be consumed by components instead of raw values:
`--bg`, `--surface`, `--surface-raised`, `--border`, `--text`, `--text-muted`,
`--accent`, `--accent-hover`, `--accent-soft`, `--accent-glow`,
`--accent-text`, `--status-completed`, `--status-waiting`,
`--status-running`, `--status-failed`, `--status-pending`, `--overlay`,
`--canvas-ground`, `--canvas-dot`, `--canvas-glow`, `--flow-mid`,
`--flow-light`, `--sweep-1`, `--sweep-2`, `--sweep-3`, `--sweep-wait`,
`--pulse-run`, `--pulse-wait`, `--pulse-fail`,
`--radius-card`, `--radius-control`, `--radius-pill`, `--space-1`,
`--space-2`, `--space-3`, `--space-4`, `--space-6`.
