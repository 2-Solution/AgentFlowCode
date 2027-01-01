# 0031: The default workflow decides and asks like AgentFlow's fixed workflow

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #18: the steps and edges of our default workflow match AgentFlow's
`default_workflow.py`, the behaviour did not. AgentFlow's engine

- lets the Architect ask option questions **only where the requirement is
  unclear**, several if needed, and go on with the answers in the same step;
- takes the plan back to the Architect only with written feedback, at most
  three times;
- consolidates the review findings **without asking**: blocking findings go
  back to the Implementer, none go on; after five review rounds a person
  decides;
- marks the work Ready for PR only after a person confirmed it.

Ours asked one question every time and gave the answer to the next step, asked
the user whether changes are needed, and after the loop limit took the default
answer silently ("approve", "no findings").

## Decision

- **Questions of the agent.** With `question.agentChoices` the agent returns
  any number of `agent-question` blocks. None: the step is done. Otherwise
  they are asked one after the other, and all answers go back to the same
  agent with its task and its work so far. The iteration count stays. This
  replaces the part of ADR 0029 where the declared question applied when no
  block came; that now happens only for a block that cannot be read, so a
  question never gets lost. Automatically answered questions are asked once.
- **Findings decide.** `question.byFindings: true` makes a step decide by the
  reviews before it, without an agent. Reviewers return a `review-findings`
  JSON block; each finding says whether it is blocking. Blocking findings take
  the loop up to `maxLoops` times (4 loops are 5 review rounds). The question
  is asked only when they are used up, or when a review gave no readable
  verdict: a missing verdict never counts as passed.
- **Feedback loop.** `question.loop.feedback: true`: typed text takes the loop
  and is handed to the target. After `maxLoops` rounds only the other choices
  stay, and a person still decides. Other loops keep ADR 0007 (the default is
  taken at the limit).
- **Steps without an agent.** Roles `approval` and `terminal` hand their
  message on; no agent is called.
- **Hand-over.** A step after a question gets what the asking step produced
  together with the answer, not the answer alone.

## Consequences

- No database change: feedback is the stored answer.
- Seeding runs only on an empty catalog. An existing installation keeps its
  stored default workflow until someone replaces the YAML.
- `StubAgents:BlockingReviewRounds` lets stub reviews block, to show the loop.
- Known differences to AgentFlow: accepting open findings or finishing needs no
  written reason, there is no check of the worktree state before Ready for PR,
  and the three Architect-Implementer-Reviewer samples stay although AgentFlow
  has only one workflow.
