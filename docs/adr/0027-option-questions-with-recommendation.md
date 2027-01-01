# 0027 — Option questions with a recommended choice; free text is the fallback

- Status: Accepted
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
- **UI.** `RunQuestionPanel` names the recommendation in a line ("The agent
  recommends: …"), marks the recommended choice's button with an accent ring
  and the suffix "(recommended)", and shows the typed-answer field only when
  `freeText` is set. The `agentflow-default` sample's architect question is an
  option question (`recommended: recommendation`, `freeText: true`) whose
  prompt instructs the agent to propose 2–4 concrete options and mark the one
  it recommends.
- **Free text is the fallback**, never the default shape: a question without
  `choices` stays an explicit author choice (ADR 0024), while the default
  authoring guidance is choices + recommendation + optional free text.

## Consequences

- Old YAML without `recommended`/`freeText` parses unchanged; both fields are
  optional and nullable end to end.
- The recommendation is authored statically in the workflow YAML; a dynamic
  per-run recommendation from the agent would need the node runtime to emit
  it, which is outside this issue.
- Existing canvas interaction code (ADR 0026) is untouched.