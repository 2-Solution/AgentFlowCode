# ADR 0048: One implementer per work package, at the same time

Status: accepted (issue #39)

`agent.parallel: 2..5` at an implementer lets several work at once. The orchestrator
before it gets the instruction to split the work and answers with a `work-packages`
block: title, task, files, what it depends on. At most 10 packages. Without a readable
block, or with one package, a single implementer does all as before.

**Order.** Packages that wait for another one or name the same file never run together.

**Own worktrees.** Each package has a worktree and a branch `agentflow/<run>-p<n>`,
directly below the root of the worktrees because the agent container takes no other
place. Each agent starts in its own. In the container nothing stops it from reading or
writing another one: the limit of ADR 0038 holds here, too.

**Together again.** The system, not an agent, merges one package after the other into the
branch of the run. When one collides the merge is undone and that implementer does its
package again on top of the rest. Then the worktrees and branches go.

**Only the first round is split.** What a check or a review sends back goes to one
implementer in the worktree of the run. The split step is one entry of the journal: after
a restart in the middle of it, it starts again on top of what was merged already.

Cost: every package is an agent call of its own with the full brief. It pays off for work
with independent parts, so the default stays 1.
