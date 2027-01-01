# 0003 — Microsoft Agent Framework as the orchestration runtime

- Status: Accepted
- Date: 2027-01-01

## Context

The engine must execute multi-node agent workflows: sequential agent steps,
conditional loop backs, a pending external input (the human question) and a
stream of events to observe. A Python reference implementation (AgentFlow)
exists, but this project is .NET.

## Decision Drivers

- First-class .NET support, LTS-aligned (net10.0)
- Human-in-the-loop waiting without polling
- Event stream for live UI updates
- Graph export for the UI

## Decision

`Microsoft.Agents.AI.Workflows` 1.29.0 (stable) is the engine:

- The `OrchestrationService` starts runs with
  `InProcessExecution.RunStreamingAsync(workflow, message)` and keeps the
  returned `StreamingRun` handle.
- The service consumes `handle.WatchStreamAsync` in a background loop and
  translates events into domain state: `ExecutorInvokedEvent` /
  `ExecutorCompletedEvent` → NodeRun state, `RequestInfoEvent` →
  AgentQuestion, `WorkflowOutputEvent` → run completion,
  `ExecutorFailedEvent` / `WorkflowErrorEvent` → failure.
- Questions are `RequestPort`s; answering while the enumeration has ended
  (run idle with pending requests) revives the run with
  `handle.SendResponseAsync(request.CreateResponse(choice))` followed by a
  new `WatchStreamAsync` enumeration. Verified in the orchestration unit
  tests (ask, pause and max-loops cases).
- Loop semantics are expressed as a switch on the router executor
  (`AddCase` for the loop choice, `WithDefault` for the end), not as
  engine-internal loops.

## Consequences

- No second workflow engine is maintained; the domain layer only models
  state and never touches the engine API.
- The service must hold run handles in memory; runs survive only as long
  as the process lives (persistence records history, not resumability —
  checkpoint/resume is a later slice).
- MAJOR bumps of the MAF package can change event semantics; the unit tests
  execute the real engine to catch that.

## Alternatives considered

- Own state machine: rejected, reimplements MAF for no gain.
- Durable Task Framework / temporal-style engines: rejected, heavier than
  needed and weak on the in-process question/answer pattern.
