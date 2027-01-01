# 0008 — Agent adapters behind the executor contract; stubs first

- Status: Accepted
- Date: 2027-01-01

## Context

Workflow nodes call agents (architect, implementer, reviewers). The first
slice must run the whole pipeline without any LLM or CLI dependency, but the
engine and orchestration code must already be written against the real
thing.

## Decision Drivers

- Deterministic, fast, offline-runnable first slice
- The real harness (e.g. a headless CLI agent) must slot in without engine
  changes
- The YAML already names the harness per agent

## Decision

Each `InvokeAgent` action becomes a `StubAgentExecutor` (an
`Executor<FlowMessage, FlowMessage>` in the MAF sense) that produces a
deterministic output string derived from the incoming message and the
agent's role and harness. Real adapters will implement the same executor
contract per harness; `MafWorkflowFactory` decides which executor to
instantiate from `agent.harness` (`stub` today).

The output text embeds role/harness so UI and tests can assert which agent
produced which step.

## Consequences

- The whole stack is verified end to end by tests without models.
- Swapping in a real harness is a factory change plus one executor class;
  the event translation and question handling are untouched.

## Alternatives considered

- Mocking at the orchestration level only: rejected, the engine wiring
  (ports, switches, loop edges) would stay untested.
- Calling a real LLM behind a flag: rejected, violates the offline,
  deterministic first-slice requirement.
