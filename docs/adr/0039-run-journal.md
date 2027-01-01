# ADR 0039: A journal of steps lets a run survive a restart and shows its context

Status: accepted (issues #30, #38)

A run lived in the memory of the API. After a restart its question could not be
answered, and nobody could see what an agent had been told.

- **Journal.** Every finished step is kept with its whole briefing and its raw
  answer (`run_steps`).
- **Replay.** A resumed run plays its workflow from the start. A step in the
  journal gives its old answer and is not done again; answered questions are
  answered from the store. All state (loops, plan, hand-overs, pull request)
  arises from the same code as in the first pass, so there is no second copy of it.
- **When.** The API resumes open runs at its start. A failed run offers
  "Repeat failed step", which is the same operation.
- A step that was interrupted runs again. Its worktree is kept as it was.
- A run keeps the workflow it began with (`WorkflowYaml`).
- The details of a run show per step what it was given and what it handed on.

Rejected: the checkpoints of the Agent Framework. They store the state of every
executor in a format of the library, and would not show what an agent was told.

Consequences: a replay needs every decision between two steps to be a pure
function of the answers. Runs from before this change cannot go on; they end
with a message that says so.
