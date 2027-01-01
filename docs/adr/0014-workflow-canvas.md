# 0014 — Workflow canvas: a third view over the structured spec

- Status: Accepted
- Date: 2027-01-01

## Context

Workflows are edited as YAML or through the structured forms (ADR 0002).
Both views hide the shape of the flow; a visual canvas makes the sequence
and the review loops directly manipulable.

## Decision Drivers

- One source of truth: YAML → structured spec → canvas; canvas edits go
  back through the same model, nothing canvas-specific is persisted
- Framework-light: Blazor Server with plain SVG and DOM events
- The YAML dialect (ADR 0002) does not change: sequential edges are the
  node order, review loops come from question loop configuration

## Decision

The workflow detail page gets an editor mode switch (YAML / Canvas /
Structured forms). The canvas (`WorkflowCanvas.razor`) renders the
`WorkflowSpec` — the same model the forms and the YAML writer use — as
draggable node cards on an SVG edge layer:

- **Nodes:** add (appends to the sequence), remove, select (opens the
  shared structured node form for property editing).
- **Sequential edges** are drawn from the node order and cannot be deleted
  directly; connecting node A to node B moves B to directly follow A.
- **Loop edges** come from question loop configuration; connecting back to
  an earlier node sets the source's question loop, clicking a loop edge
  removes it. Connecting a node to itself is rejected; a back edge on a
  node without a question is rejected with guidance.
- **Node positions** live only in client-side component state and are never
  persisted — the YAML schema has no natural place for them and layout is a
  per-session concern.

All gestures are pure model operations in `WorkflowCanvasOps`
(Application layer), so the round trip canvas → spec → YAML → spec is unit
tested without a UI, and the canvas stays thin. The live graph preview and
the YAML editor remain synchronized through the existing save paths.

## Consequences

- Every canvas state is a valid, parseable workflow by construction — the
  canvas cannot express anything the parser would reject.
- Free-form edge graphs (skip edges, diamonds) are not expressible in the
  current dialect; the canvas mirrors that limitation instead of inventing
  YAML syntax.

## Alternatives considered

- A JavaScript canvas library (React Flow & co.): rejected — React-centric
  or commercial licensing, and a second model of the truth next to the spec.
- Persisting positions in YAML: rejected for now — nothing consumes them;
  revisited only if the dialect gains a documented place for layout.

## Update: names of the views (issue #93)

"Canvas" is now "Chart" and "Structured forms" is now "Table". Both have the
same panel beside them; see ADR 0030.
