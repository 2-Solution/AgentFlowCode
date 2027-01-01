# 0024 — Questions: free text and choices coexist; answers feed the node conversation

- Status: Accepted
- Date: 2027-01-01

## Context

AgentFlow's engine (`backend/agentflow/workflow/models.py` in the reference
implementation) raises questions with **free-text answers** (up to 4000
characters) or fixed choices, and feeds the answer back into the running
agent's conversation. AgentFlowCode's format (ADR 0002) had only fixed
choices: a question had to declare at least one, and the answer endpoint
accepted a choice. The sample's Architect gate was therefore a binary
approve/revise yes/no question, and a user could not explain their
understanding of requirements in their own words.

The AgentFlow default workflow shows the pattern to port: the architect
runs **discovery** (open questions about requirements and assumptions, free
text), and approval of requirements, assumptions and the plan happens at a
**dedicated approval step** (`requirements_gate`), not as a gate inside the
architect node.

## Decision Drivers

- Free text is the right tool for understanding ("what is your
  understanding of the requirements?"); fixed choices are the right tool
  where enumeration is intended (an approval).
- Backward compatibility: existing workflows, samples and API clients use
  `choice` — nothing may break.
- The answer must reach the node that continues, so the agent works with
  the user's understanding, not a placeholder.
- No prompt or answer text in logs (observability privacy).

## Decision

- **YAML format**: a `question` block **without `choices`** is a free-text
  question — the user types an answer. `WorkflowYamlParser` accepts it; the
  validation rules for a choice question (default in choices, loop on a
  choice) do not apply. Free-text questions reject `default`, `loop` and
  `mode: auto` (there is nothing to auto-answer with; a loop needs a choice
  to trigger on) with a collected validation error.
- **Model**: `QuestionSpec.IsFreeText` (and the equivalents on
  `WorkflowNodeSpec.Question` and `WorkflowGraphQuestion`) is derived from
  an empty choice list — no new field, no migration. `QuestionSpec` keeps
  `Default = string.Empty` for free-text questions.
- **Graph mapping**: a free-text question node renders like a question node
  and is additionally marked: `WorkflowGraphNode.IsFreeTextQuestion`, the
  Mermaid label marker `(?)` vs `(?✎)`, the SVG marker likewise, and the
  run-view node card says "asks (free text)".
- **Answer plumbing**: `IOrchestrationService.AnswerQuestionAsync(runId,
  questionId, answer)` validates by question type — a choice question
  requires one of its choices (`InvalidQuestionChoiceException`), a
  free-text question a non-empty trimmed answer of at most
  `InvalidQuestionAnswerException.MaxLength` (4000) characters
  (`InvalidQuestionAnswerException`). Both map to HTTP 400. The answer is
  sent through the existing `RequestPort` response, so the node's
  conversation receives it as the incoming message content exactly like a
  choice did (the stub harness output carries it; `ContinueExecutor`
  forwards it to the next node). The question-answered run event no longer
  quotes the answer (observability privacy).
- **API**: `AnswerQuestionRequest` carries the choice in `choice` and the
  typed text in `answer` (both optional, exactly one used; JSON binding
  stays backward compatible). The controller decides by the stored
  question's choice list which field is required. `QuestionDto` is
  unchanged — an empty `choices` array is the free-text marker.
- **UI**: the question block of the run view moved to
  `RunQuestionPanel.razor` (shared, bUnit-tested): choice questions render
  the choice buttons as before; free-text questions render an `af-input`
  answer field (`maxlength=4000`, submit disabled while blank) plus a
  submit button in `.question-answer`.
- **Sample**: `SampleWorkflows.AgentFlowDefault` and
  `samples/agentflow-default.yaml` were updated **in place** — architect
  discovery asks one free-text understanding question ("what is your
  understanding of the requirements, and which assumptions or open points
  should the plan address?"), a new `requirements-approval` node (fixed
  choices approve/revise, "revise" loops back to the architect, maxLoops 2)
  is the confirmation step, and the rest of the flow is unchanged. The
  seeded live row is updated separately via `PUT /api/workflows/{id}`.
- **Consolidate gate stays binary** (no-findings/fix with the fix loop to
  the implementer): the loop needs a choice to trigger on, and "fix" vs
  "no findings" is genuinely an enumeration. The revision feedback itself
  is free-text-shaped and is the follow-up (a feedback question feeding the
  loop, like AgentFlow's decision trees), not part of this record.

## Consequences

- Workflow authors can ask open questions; the parser, writer (round-trip
  without `choices`/`default`), graph and run view all understand the
  shape. A free-text question with `mode: auto` is rejected at parse time,
  so there is no silent auto-answer path for it.
- The answer endpoint accepts two fields; old clients that only send
  `choice` keep working for choice questions. Free-text answers longer than
  4000 characters are rejected (AgentFlow's cap).
- Run questions are stored unordered after persistence; tests and clients
  must select questions by node id, not by list position (this bit the
  integration test first).
- The seeded AgentFlow default workflow changes shape (one more node, the
  architect's question becomes free text); runs of the old seeded row keep
  working because the format stays valid.

## Alternatives considered

- A dedicated `type: free-text` field: rejected — an empty choice list is
  already the marker everywhere (`ChoicesJson` "[]", `QuestionDto.Choices`
  empty), so a second source of truth would only add validation surface.
- Reusing `choice` for the typed answer (overloading the field): rejected —
  a choice question validates membership against its list; the same field
  would then mean two things on one endpoint.
- A second sample workflow for the understanding-first shape: rejected —
  the AgentFlow default should show the AgentFlow behaviour; the binary
  gate was the thing to replace, not an extra variant to keep alive. The
  ask/auto/pause samples (choice questions) stay as they are.
- Decision-tree questions (choice paths with context/risk, as in
  AgentFlow's `QuestionRequest.decision`): deferred — free text covers the
  understanding use case; trees are a follow-up like the feedback-shaped
  consolidate gate.
- Feeding the answer back by mutating the node's conversation history
  directly: rejected — the MAF `RequestPort` response already delivers the
  answer into the flow, and the inference executor sends the incoming
  message; a second channel would diverge for stub and inference harnesses.