# 0033: Every agent gets the facts of the run and a hand-over of each specialist

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #24: a run started with the title of the task only, and each step saw
nothing but the answer before it. With a real model the architect planned 5
failures and 15 minutes although the task said 7 and 23, and in a later round
a reviewer judged invented code of another topic.

## Decision

- A `RunDossier` per run keeps, word for word, the task, the answers of the
  user and the approved plan. Every agent gets them. A plan that was sent back
  is no longer handed on as approved.
- Each agent ends its own answer with a short `handoff` block (result,
  decisions, open points). No extra model call. Without a block the start of
  the answer stands in.
- Hand-overs are marked as the specialist's own account, to be checked.
  Reviewers and the final check also get the latest work of the implementer, a
  repeated step its own last result.
- Each role has its own instructions, following AgentFlow's.

## Alternatives

- *A separate step that summarizes:* slower, and it sums up work it did not do.
- *Only summaries:* lose exact values, the fault this record starts from.
- *Hand-over through the ticket:* agents would have to find their context in a
  growing list of comments, others can write there, and every step would need
  the tracker. The ticket stays the source of the task; writing the plan and
  the result back to it can be added for people to read.

## Consequences

- The dossier lives in memory like the run itself; a restart ends both.
