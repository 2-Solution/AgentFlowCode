# 0068 Processes above the workflows, and recurring work

Status: accepted
Date: 2027-01-02
Extends: 0023, 0046, 0065 (issues #54, #69)

## Context

Every step was defined, but not the way of a ticket through the steps. Whether something may be
built, who looks at it, and how much is under way at once was nowhere to be seen. Work that comes
again and again had a trigger, but no ticket, no check and no protection against running twice.

## Decision

**Two levels.** A process says which states a ticket goes through, what has to be true for each
move, who works in a state, and in which rhythm. A workflow does the work at one point of it. A
backlog chooses a process; without one everything stays as it was.

```yaml
kind: Process
id: kanban
title: Continuous flow
states:
  - { id: ready, title: Ready, is: open }
  - { id: build, title: In work, is: inProgress, limit: 3, by: workflow, then: review, otherwise: ready }
  - { id: review, title: Review, is: inProgress, by: person, limit: 5 }
  - { id: done, title: Done, is: done }
moves:
  - { from: ready, to: build, rules: [described, dependencies-done] }
  - { from: review, to: done, rules: [approved] }
  - { from: review, to: build }
rhythm: { days: 14, starts: 2027-01-04 }
```

- **`is`** maps a state to one of the four the trackers know. They are mapped, not kept twice: what
  the tracker cannot say stays here, and when somebody moves the ticket there, it goes to the first
  state that fits.
- **`by: workflow`** starts a workflow when a ticket arrives: the usual one of the ticket, or one by
  name per ticket type (`workflows: { Bug: hotfix, "*": build }`). Its end moves the ticket to
  `then`, its failure to `otherwise`; without that the ticket stays and says why.
- **Limits** count tickets in the state. What does not fit waits, in the order of the backlog.
- **Automatic moves.** A move with `auto: true` happens as soon as its rules are true.
- **Rules come from a catalogue.** The process part brings `described`, `dependencies-done`,
  `children-done`, `approved`, `run-succeeded`, `in-cycle`. Other parts add theirs: the coding part
  adds `merged` and `released:<stage>`. The process itself knows nothing of git, pull requests or
  stages; an architecture test keeps it so. No language for conditions until somebody needs one.
- `approved` means a person makes the move. An agent never does.

**Recurring work** belongs to a project: what, when (a schedule, or the start or end of a cycle),
for which repositories, with which workflow. When it is due, for each repository:

1. Nothing happens while its last ticket is not finished. Never two at once.
2. A check without AI, one of the own step types, may say that there is nothing to do.
3. An ordinary ticket is made in the backlog and started. What was missed is made up once.

The tickets go to a backlog kept here; new tickets at a tracker are not made. Steps and agents run in
the sandbox as always (ADR 0038): what a check prints goes into the ticket marked as data, checks get
no keys, and an agent writes only to the branch of its run.

The file has a published schema, `docs/schemas/process.schema.json`.

## Not chosen

- **BPMN with an engine.** It has no questions of agents, review loops or tools per step, and would
  be a second thing that starts work.
- **One workflow that holds everything.** A ticket may rest for weeks between two states; a run
  that long cannot be changed or looked at.

## Consequences

- A change of the process moves no ticket. One whose state is gone goes to the first that fits.
- Where a process is chosen, the automation of the project (ADR 0023) creates no tasks for it.
