# 0029 — Option questions with a recommended choice; free text is the fallback

- Status: Accepted; what happens without a question block is changed by ADR 0031
- Date: 2027-01-01

## Context

Issue #12 (user feedback): when the architect's understanding step is
ambiguous it should ask the way Claude Code asks in the terminal — an option
question where the **agent** enumerates 2–4 concrete choices and names the one
it **recommends**, and the user decides. ADR 0024 made free text and choices
coexist, but its default shape still put the typed answer field beside plain
choices with no guidance: nothing told the user which answer the agent would
pick, and the sample workflow's question was not an option question.

## Decision

- **Grammar.** A question with `choices` may carry `question.recommended:
  <choiceId>` — the answer the agent recommends — and `question.freeText:
  true` to offer a typed fallback beside the buttons. Both are validated:
  each is only valid on a choice question, and `recommended` must be one of
  the declared `choices` (case-insensitive). The writer round-trips both.
- **Model and run.** `WorkflowSpec.Question` carries `FreeText`; the parser
  emits the validated values; the graph builder drops `recommended` on
  choice-less questions. `AgentQuestion` persists `RecommendedChoice` and
  `AllowFreeText`; the orchestration service stamps every question a node
  raises (including re-asked ones) from its spec; `RunMapper` exposes both in
  the live-run question DTO.
- **The agent proposes the options.** `question.agentChoices: true` lets the
  agent phrase the question itself: it returns a fenced `agent-question` JSON
  block with the question, two to four options (label and reasoning) and the
  option it recommends. `AgentQuestionProposal` validates the block, takes it
  out of the node output and hands it over on `FlowMessage`. Real agents get
  the format as part of their system prompt; the stub agent returns fixed
  options through the same path. Without a usable block the declared question
  applies (its choices, or a typed answer). `agentChoices` cannot be combined
  with `loop`, which is bound to a declared choice.
- **The stored question decides.** Answers are validated against the choices
  persisted on the question, not against the workflow definition.
- **`maxLoops` bounds only the question's own loop.** A question without a
  loop that is raised again, because a later node looped back, reaches the
  user again instead of being answered by default.
- **UI.** The run view marks the recommended choice, shows the reasoning per
  option and offers the typed answer only when `freeText` is set.
- **Free text is the fallback**, never the default shape: a question without
  `choices` stays an explicit author choice (ADR 0024), while the default
  authoring guidance is choices + recommendation + optional free text.

## Consequences

- Old YAML without `recommended`/`freeText` parses unchanged; both fields are
  optional and nullable end to end.
- `agent_questions` gains three columns, and `answer` grows from 200 to 4000
  characters, the length typed answers were already allowed to have.
- Existing canvas interaction code (ADR 0026) is untouched.
