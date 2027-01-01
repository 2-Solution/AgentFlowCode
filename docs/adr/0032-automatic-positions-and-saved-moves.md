# 0032: Cards are placed automatically, moves are saved with the workflow

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #22: the run view placed the default workflow at AgentFlow's fixed
coordinates and every other workflow automatically. Moved cards were kept in
the browser (run view) or lost with the page (editor).

## Decision

- **One rule for every workflow.** Columns follow the order of the steps in the
  YAML, branches of a fork stack around one line, and the middles of all single
  cards lie on that line. In the run view cards differ in height, so the middle
  is kept when a card grows. The fixed coordinates of ADR 0030 are gone.
- **Moves are saved with the workflow** (`workflows.LayoutJson`), at once after a
  drag, for everyone. They are no part of the YAML: the definition and its
  change date stay untouched. Endpoint: `PUT /api/workflows/{id}/layout`.
- **Saved as distance from the automatic position, in columns and rows.** The
  run view and the editor have cards of different sizes and the editor shows
  the fork as a card of its own; relative units fit both, and a saved move
  still fits after steps were added.
- **Auto layout** in both views forgets all moves.

## Alternatives

- *In the YAML:* every drag would change the definition.
- *In the browser (before):* lost on another computer, unknown to the editor.

## Consequences

- One nullable column for both database providers. Positions stored in a browser
  before are not taken over.
- Two people moving cards at the same time: the last one wins.
