# ADR 0046: Workflows that work on a backlog

Status: accepted (issue #40)

`trigger.kind: OnBacklog` makes a workflow work on a whole backlog instead of a
ticket. It has no worktree. Its steps are triage (an agent), `run: applyPlan` and
`run: startWaves`; the parser refuses them in a workflow for tickets, and the steps
for tickets here.

**Triage** answers with one `backlog-plan` block: per item the wave, what it waits
for, a person or agents, the workflow and labels. The system reads it, drops what a
triage may not change and says so, and corrects it until it can be worked off: no
item waits for a later wave, no circles, no gaps between waves.

**Approval.** A person can change the proposal in the question dialog. Each change is
saved at once, so the approval takes what is on the screen. Once the plan is applied
it can no longer be changed there, only at the items.

**Waves** start the items of a wave as ordinary tasks, at most `limit` at a time, and
go on when the wave is done. An item for a person is not started; the run waits until
that person sets it to done. Agents cannot be started on it either.

The workflow of an item comes first, then the one of its item type, its backlog and
its project.
