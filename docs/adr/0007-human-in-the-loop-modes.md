# 0007 — Human-in-the-loop: question modes auto / ask / pause

- Status: Accepted
- Date: 2027-01-01

## Context

AgentFlow (the reference) lets agent nodes ask a human and either wait for
the answer, park the run, or continue on its own. The engine must express
all three without polling.

## Decision Drivers

- One declarative switch per question in the YAML
- The run must be resumable after an arbitrarily long wait
- The answer is always one of the declared choices

## Decision

Every question declares a `mode`:

- `auto` — the orchestration service answers immediately with the declared
  default choice and records the question with `AutoAnswered = true`; the
  run never waits. Also used when `maxLoops` is reached in a loop question.
- `ask` — the run parks in `WaitingForUser`, the question is stored with a
  pending external request; the REST answer endpoint (or the UI modal)
  submits a choice, which revives the MAF run via
  `SendResponseAsync` + a new `WatchStreamAsync` enumeration.
- `pause` — like `ask`, but the run state is `Paused` and a `RunPaused`
  event is emitted; it stays parked until answered (same revive path).

Validation and semantics enforced by the orchestration service: a choice
must be one of the question's choices (`InvalidQuestionChoiceException`,
HTTP 400), only the current open question can be answered and only while
the run is live (HTTP 409 otherwise).

Since ADR 0024 a question without choices is free text: the answer must
then be a non-empty trimmed answer of at most 4000 characters
(`InvalidQuestionAnswerException`, HTTP 400) and `auto` / the maxLoops
auto-answer never applies — the run always waits for the human.

## Consequences

- Waiting costs no resources: the MAF enumeration has ended while the
  request is pending, and answering restarts it.
- Only one question can be open per run at a time (sequential graphs).

## Alternatives considered

- Timeout-based auto-answer: rejected for this slice, an explicit mode is
  clearer; may be added per question later.
- Interactive engine callbacks into the UI: rejected, couples the engine to
  the presentation layer.
