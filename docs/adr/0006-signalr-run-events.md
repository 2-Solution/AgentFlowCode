# 0006 — SignalR for live run events

- Status: Accepted
- Date: 2027-01-01

## Context

The run page must show node state changes and events as they happen, and
answer questions without polling.

## Decision Drivers

- Push updates from the orchestration loop to connected browsers
- Never break a run because a broadcast fails
- Also usable outside the browser (hub is a plain client API)

## Decision

- `IRunEventBroadcaster` (Application port) implemented by
  `SignalRunEventBroadcaster`: broadcasts a `RunEvent` message to the hub
  group `run:{runId}`; every exception is caught and logged, never
  propagated into the orchestration loop.
- The Blazor app connects its own `HubConnection` (`/hubs/runs`), joins the
  run group on page load and re-renders from the pushed event.
- The run page additionally reloads the full run state on each event, so a
  missed incremental update cannot desync the view.

## Consequences

- Real-time updates are best-effort; correctness comes from the reload.
- A hub outage does not affect run execution.

## Alternatives considered

- Polling from the browser: rejected, wasteful and laggy.
- Server-side Blazor streaming without a hub: rejected, the hub is also the
  contract for non-browser clients.
