# 0004 — Blazor Server for the UI

- Status: Accepted
- Date: 2027-01-01

## Context

The UI shows the task list, a live run graph (mermaid), node statuses and
question modals, updating in real time from run events.

## Decision Drivers

- One stack (C#) end to end
- Real-time updates without a separate SPA build
- Server-side rendering keeps the graph rendering logic simple

## Decision

Blazor Server ("Blazor Web App", interactive server render mode) with:

- `RunEventClient` (SignalR client) subscribing to the API hub and raising
  a .NET event the run page re-renders on.
- Mermaid rendered by the browser via a small JS interop module
  (`wwwroot/js/agentflow.js`, mermaid 11 from CDN) with the node-card grid
  as the no-JavaScript fallback.
- Design tokens in `wwwroot/app.css` per `docs/styleguide.md` (ADR 0009).

## Consequences

- A circuit per browser session; the SignalR client lives in the circuit,
  reconnecting automatically.
- Mermaid needs the CDN; offline the fallback view stays usable.
- No WASM/prerender complexity in this slice.

## Alternatives considered

- Blazor WASM: rejected, double hosting complexity for no benefit here.
- React/TypeScript SPA: rejected, second toolchain against the brief.
