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

A person chooses the colours on the account page (issue #85): **AgentFlow Code**, the
default with its green, light or dark as the system is; **Light** and **Dark**, calm and with
one quiet blue (`wwwroot/themes.css`, the same tokens). `js/theme.js` sets `data-theme`
(`code`, `light`, `dark`) and `data-scheme` (`light`, `dark`) on the root before the first
paint. Styles for a light ground ask for `data-scheme`, never for `prefers-color-scheme`.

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
- **Question dialog** (`.question-dialog`, ADR 0030) — lies over the run
  canvas, which is inert meanwhile: the question, one `.dc-branch` per choice
  with the agent's reasoning (`.dc-leaf`), "Agent's pick" on the recommended
  one and "Other…" for a typed answer. Keys: digits, O, Enter, Escape. Below
  814 px of canvas width the columns stack.
- `.event-log` — monospace, muted timestamps, one line per run event; in the
  run view inside the details drawer.
- **Sidebar navigation** (ADR 0017, styled in `MainLayout.razor.css`) — a
  left `af-sidebar` (surface background, border, 240 px) with the logo +
  "AgentFlow Code" wordmark ("Code" in `--accent-text`), one inline-SVG icon per `NavLink`
  (`--text-muted`, `--accent-soft` + `--accent-text` when active) and a
  footer with the version and a collapse toggle. From 768 px the toggle
  collapses the sidebar to a 72 px icon rail (labels hidden, `title`
  tooltips); below 768 px the sidebar is an off-canvas drawer behind a
  hamburger button, with a `--overlay` backdrop. The logo is the same
  three-node flow motif everywhere: muted source/branch nodes, one
  `--accent` target with glow.
- **Head of a page** (`PageHead`, ADR 0061) — a header with the title and a muted note, and at
  the right, from the layout, help, account and sign out. Below it a sub header with
  what can be done on the page: views and filters at the left, the main action at the right
  (`.page-sub-end`). Without operations there is no sub header. Both stay while the page scrolls.
- **Lists** — one line per thing, all texts start at the top. 50 lines first, `MoreRows` loads
  the rest while one scrolls. Rows that change by themselves stand in a `LiveArea` with
  `data-live` (key), `data-mark` (what may change) and, in columns, `data-lane`.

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
- **The run page** (`.af-look`, ADR 0030) has AgentFlow's look; its tokens
  live in `wwwroot/agentflow-look.css` and apply only there. Cards are
  `.wf-node` with the state as class (`RUNNING`, `WAITING_FOR_USER`, …);
  edges that carry work are `.wf-edge-flow`; a handoff sends a capsule along
  the edge. The camera frames the steps that need attention; a pan, zoom or
  drag by the user holds the view until that changes.
- **The editor canvas** (`.canvas-surface`) keeps the dotted ground and the
  shared `GraphLayout` geometry (180x74) on the same camera (ADR 0027).
- Interaction (ADR 0026, ADR 0028): cards are draggable, the ground pans, a
  drag suppresses the click that follows it, "Auto layout" restores the
  arrangement. Wheel zoom is anchored at the cursor and follows the scroll
  delta; `wwwroot/js/flow-canvas.js` claims the wheel so the page never
  zooms along.
- All motion is gated by `prefers-reduced-motion`.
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

## Who does a step

Every step shows who does it (issue #89), by form, sign and word: an **agent** has a round card and a spark,
the **system** a square one and a gear, a **person** a card with a round left side and a head. Only what a
model does wears the accent; the colour of a border stays for the state. The rule is in `StepActors`, the
sign in `ActorMark`, the key beside a chart in `ActorLegend`.
