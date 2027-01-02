# 0065 Events start workflows

Status: accepted
Date: 2027-01-02
Extends: 0002, 0014 (issue #88)

## Context

A workflow worked on a ticket or on a backlog, and that stood in a field beside the chart. Nothing
could start by itself when a release failed, a stage went silent, or at six in the morning.

## Decision

- **`trigger.kind` stays** and says what a workflow works on. **`trigger.events`** is new and lists
  what starts it besides a person:

  ```yaml
  trigger:
    kind: OnTaskCreated
    events:
      - on: release.failed
        stage: Production
      - on: schedule
        cron: 0 6 * * 1-5
        zone: Europe/Berlin
  ```

  `ticket.created`, `ticket.changed` (filter `type`), `commits.pushed`, `pull-request.opened`,
  `pull-request.changed` (`repository`), `release.succeeded`, `release.failed`, `stage.unreachable`
  (`stage`), `run.failed`, `schedule` (`cron`, `zone`). With the prefix `agentflowcode.` these are the
  types of CloudEvents.
- **In the chart** each event is a round start node, as in BPMN, beside the one of a person; the end
  is a node, too. They are drawn from the trigger and are no steps.
- **We look, nobody calls.** A watcher compares the sources with a mark it keeps for each workflow,
  project and event. So no address has to be open to the outside. Own data is looked at every 30
  seconds, other servers every two minutes (`Events:Seconds`, 0 switches it off).
- **Once at most.** The mark is kept before the run starts. The first look only learns how things
  stand. A schedule that was missed is made up once. A stage counts as silent after two looks.
- **No loops.** A run that an event started knows the workflows that led to it; none of them starts
  again by what it caused. Commits and pull requests are recognised by the branch of the run.
- An event counts in the project that owns the workflow, and in those that use a shared one.
- Every event becomes an ordinary run with an ordinary task. Its text holds facts, no orders.

## Consequences

- A squash merge that does not name the branch of the run is not recognised as its work. A workflow
  that starts by new commits and ends in such a merge can start itself once more.
- Who may open pull requests can cause a run with `pull-request.opened`. Drafts are left out; for a
  public repository the event should be used with care.
- A workflow for a whole backlog has no events yet: a person chooses its tickets.
- Recurring work (#69) and processes (#54) build on this.
