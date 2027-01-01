# ADR 0030: The run page takes the look of AgentFlow

Status: accepted (2027-01-01), issue #17

## Context

The live run should look and behave like AgentFlow's task page. Earlier
rounds (ADR 0025 to 0028) came closer but the page did not keep up with a
run: every event built a new diagram while the canvas stayed subscribed to
the first one, the page joined the run's event group before it had a
connection, and the script and styles of Z.Blazor.Diagrams 3.0.5 were not
served.

## Decision

- **Only the look is taken over.** The page stays Blazor Server on
  Z.Blazor.Diagrams; AgentFlow's Vue front end is not. Tokens, cards, edges,
  handoff capsules, activity panel and decision dialog are restated in
  `wwwroot/agentflow-look.css`, scoped to `.af-look`, with credit in `NOTICE`.
- **One diagram per run.** `RunGraph` updates cards and edges in place and
  builds a new diagram only when the steps or edges change. `FlowCanvasHost`
  keys the library canvas by diagram.
- **Camera.** The view frames the steps that need attention (waiting, failed,
  running), at reading size. A pan, zoom or drag holds the view until other
  steps need attention, or until "Focus active" (F).
- **Questions** open as a dialog over the canvas. An approval with fixed
  choices is decided on its card.
- **No invented numbers.** The activity panel shows recorded events only.
  Context and spend read "not reported"; the docks of unrecorded calls
  (files, shell, git and so on) stay dotted.
- **Live updates.** `RunEventClient` is scoped to the circuit, connects before
  it joins, and joins again after a reconnect. The API stays the source of
  truth: an event only triggers a reload of the run.
- **Z.Blazor.Diagrams 3.0.4.1, not 3.0.5.** 3.0.5 ships its static files only
  through a package manifest that the .NET 10 SDK used here does not pick up,
  so `script.js` and `style.css` answer 404 and the canvas ends the circuit.
- **`StubAgents:DelaySeconds`** (default 0) slows stub agents down so that the
  running states of a demo run can be seen.

## Consequences

- Replaces the run view visuals of ADR 0025, the question overlay of issue
  #15 and the follow rules of ADR 0026 and 0028. The editor canvas keeps its
  look and shares the host (camera, wheel, keyboard).
- Drag and zoom make a round trip to the server, as with every Blazor Server
  canvas.
- Before updating Z.Blazor.Diagrams, check that `_content/Z.Blazor.Diagrams/`
  `script.js` is served.

## Update: chart or table (issue #93)

A run is seen as a chart or as a table; the last choice is kept in the
browser, and a phone starts with the table. The table has a row for each
step, and what happened in a step stands in its row, by round: it replaces
the list "Live activity" below the canvas. Steps at work are open by
themselves. The page fills the window and does not scroll; a long table
scrolls in itself. Where the panel of the step has no room beside the
others, it is a view of its own ("Step"), as are the items of a run over a
backlog ("Items").

The designer ("Chart" and "Table" instead of "Canvas" and "Structured
forms") and the preview of a derived workflow use the same rows
(`StepRows`), with the next step and the way back in place of the times.
