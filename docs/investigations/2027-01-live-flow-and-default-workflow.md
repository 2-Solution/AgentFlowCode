# How the live flow and the default workflow were fixed (January 2027)

How the faults were found, what caused them and how the solutions came about,
wrong turns included. Decisions are in the ADRs, checks in the issues.

## Method

1. **Read the reference, not the memory of it.** AgentFlow's source is the
   specification: `frontend/src` for the look, `backend/agentflow/workflow`
   (`default_workflow.py`, `engine.py`, `prompts.py`) for the behaviour.
2. **Reproduce in a real browser** (Playwright, headless Chromium) against an
   own instance with SQLite and stub agents that take a second per step
   (`StubAgents:DelaySeconds`), so running states are visible.
3. **Measure instead of judging by eye:** the computed transform for zoom and
   animation, distances in pixels for dragging, the middles of the cards.
4. **Find the cause, then fix it once** and pin it with a regression test.
5. **Before a deploy:** dump the live database, run the migration and a whole
   run on a copy, compare row counts before and after.

## Findings

| Issue | Seen | Cause | Found by | Solution |
|---|---|---|---|---|
| #13, #16, #17 | The canvas lost its place and animations with every event | The diagram was rebuilt on each run event | Comparing element identity before and after an event | One diagram per run, updated in place (ADR 0030) |
| #14 | Canvas dead after a package update | Z.Blazor.Diagrams 3.0.5: its static files answer 404 | Network log of the browser | Pinned to 3.0.4.1 |
| #17 | Editor canvas 2 px wide | A leftover `.canvas-content` rule | Measured viewport size | Rule removed |
| #18 | Same steps as AgentFlow, other behaviour | Only the graph was ported, not the rules of the engine | Reading `engine.py` step by step next to our orchestration | ADR 0031 |
| #19 | Two-finger pinch does nothing | 1. Deltas below 25 px were rounded to nothing, and our listener keeps the event from the library. 2. An open question locked the wheel too | Sending 20 wheel events of 3 px with the ctrl key: scale stayed 1. The same test with an open question showed the second cause | Proportional zoom; the listener sits above canvas and dialog |
| #20 | Plus and minus jump | The glide existed only for framing | Counting distinct scales per key press: now about 17, before 2 | The same glide for buttons and keys |
| #21 | Editor edges hang at the top, some arc wrongly | One anchor for all edges, the top centre. Every edge going up counted as a loop (Security Review to Consolidate). Card heights differed | Screenshot, then the path generator | Anchors in the middle of the sides, loops only where declared, one card height |
| #22 | Cards of the default workflow zigzag; moves get lost | Coordinates copied from AgentFlow for this one workflow. Moves were kept in the browser, in the editor only in memory | Question of the user, then `RunCanvasGraph` and `WorkflowCanvas` | One automatic layout for all, moves saved with the workflow (ADR 0032) |

## The default workflow (#18)

The first comparison looked at nodes and edges only, and they were equal.
Reading the engine showed the difference in who decides:

| Step | AgentFlow | Ours before |
|---|---|---|
| Architect | Asks only unclear points, with options; goes on with the answers | Always one question; the answer went to the next step |
| Requirements Approval | Back only with feedback, 3 rounds, then still a person | "revise" without text, 2 rounds, then approved silently |
| Consolidate Findings | Decides by the blocking findings, a person after 5 rounds | Asked the user; after 3 loops "no findings" silently |
| Ready for PR | A person confirms | Ended by itself |

The Architect rule was pointed out by the user; the prompt in `prompts.py`
("Where requirements are unclear, ask the human") confirmed it.

Alternatives that were rejected:

- *Let an agent consolidate.* AgentFlow calls none there, and a model would
  have to be trusted to count findings. A structured verdict is testable.
- *Treat an unreadable review as passed or as blocking.* Passed hides
  problems, blocking sends the Implementer off without a finding. A person
  decides.
- *A new column for the feedback.* The typed answer already has one.

## What went wrong on the way

- The pinch fault (#19) came in with #17. The wheel test there used 100 px
  steps of a mouse, never the small steps of a touchpad. Now a test checks
  that many small deltas add up to one big one.
- The wheel was never tested while a question was open, the state every run
  starts in.
- The stored default workflow of an installation was overlooked: samples are
  seeded into an empty catalog only, so a changed sample does not reach it.

## Checks

Unit, web and integration tests, plus browser runs for: the whole default
workflow with one blocking round, sending the plan back, pinch, wheel and
plus/minus in the run view (with and without an open question) and the editor,
and reduced motion.
