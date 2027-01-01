# 0013 — Backlog workflow wiring decides the workflow of a task

- Status: Accepted
- Date: 2027-01-01

## Context

Tasks used to be created by picking a workflow from the catalog by hand.
In the project domain (ADR 0011) work enters through backlog items instead:
the project, not the person clicking, should decide which workflow runs for
which kind of work.

## Decision Drivers

- One place to change what runs for a bug vs. a story
- Task creation stays free of workflow internals (never YAML, no catalog
  knowledge in the task itself)
- Predictable resolution, no inference of the workflow from item content

## Decision

A backlog wires backlog-item **types** to catalog workflows, with a
fallback:

1. `BacklogWorkflowMapping` — per backlog, one mapping per item type
   (`Story` → workflow X, `Bug` → workflow Y). Item types are plain strings
   (local items default to `Story`); a mapping is unique per type.
2. `ProjectBacklog.DefaultWorkflowId` — used when no mapping exists for an
   item's type.
3. If neither is set, task creation is rejected with a message that names
   the item type and asks for the wiring — never a guessed workflow.

Resolution lives in `IProjectStore.ResolveWorkflowIdAsync` (item type
mapping → backlog default); the tasks API resolves it at creation time and
stores the resolved catalog workflow on the task. The UI can preview the
resolution per backlog item before creating a task.

## Consequences

- Changing the wiring changes future tasks immediately; existing tasks and
  runs keep their stored workflow.
- The tasks API rejects `workflowId` in the request: the workflow is a
  consequence of the wiring, not a client choice.

## Alternatives considered

- Choosing the workflow per task in the UI: rejected — reintroduces manual
  consistency; the wiring is the project's decision.
- Inferring the workflow from item text with an LLM: rejected for this
  slice — non-deterministic and hard to explain; the explicit mapping is
  auditable.
