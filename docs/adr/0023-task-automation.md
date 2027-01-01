# 0023 — Project task automation: every issue becomes a task by default

- Status: Accepted
- Date: 2027-01-01

## Context

Backlog items from external sources (GitHub, ADR 0016; Azure DevOps,
ADR 0019) only became tasks when the user clicked "Create task" per item
(ADR 0021). Operators want every issue to become a task by default, the
project to define when an item qualifies for processing, and a choice
between an immediate automatic start and a manual start of the attached
task.

## Decision Drivers

- Automation must be **idempotent**: refetching a backlog never creates
  a second task for the same item, and a task link survives a refetch.
- The automation **only reads** from external sources and only creates
  local state — never write-back to GitHub or Azure DevOps (ADR 0016,
  ADR 0019).
- Reuse the existing workflow resolution (ADR 0013 → ADR 0020 → backlog
  default) and the existing run-start path (`IOrchestrationService.StartRunAsync`);
  no new execution mechanism.
- Safe default: creating a task is free, starting runs costs money.

## Decision

- **Per-project automation settings** on the `Project` domain:
  - `AutoCreateTasks` (bool, default `true`) — every issue becomes a task
    by default.
  - `RequiredItemState` (internal vocabulary `Open | InProgress | Done |
    Closed`) — only items in this state qualify.
  - `StartMode` (`Manual | Automatic`, default `Manual`) — whether the
    attached task starts processing immediately or waits in the created
    state. Manual is the default because a run costs model calls;
    "immediate processing" is the project's explicit choice.
  - Persisted as plain columns (string conversions, `MaxLength(16)`);
    the API exposes and edits them via
    `PUT /api/projects/{id}/automation-settings` (invalid enum values →
    400). The project page renders the settings as an always-editable
    card (issue #7 conventions, ADR 0021).
- **One internal state vocabulary** with the source mapping kept in one
  place (`BacklogItemStateMapping` in `src/AgentFlowCode.Domain/`):
  GitHub `open`→Open, `closed`→Closed; Azure DevOps
  `New/Active/Proposed`→Open, `Resolved/Committed`→InProgress,
  `Closed/Done/Removed`→Closed; local items are Open. Unknown or missing
  states degrade to **Open** (they qualify rather than being excluded).
- **Stable item mirror keyed on (BacklogId, ExternalId).** Remote items
  are mirrored into the existing `backlog_items` table: a fetched item
  whose external id is known is updated in place (title, description,
  type, state — the row id is kept), unknown ones are inserted; the
  composite key `(BacklogId, ExternalId)` has a unique index. Local items
  (no external id) are already persisted and are skipped by the mirror.
  This is what makes the item→task link stable across refetches.
- **`BacklogTaskAutomation.SyncAsync`**
  (`src/AgentFlowCode.Application/Backlogs/BacklogTaskAutomation.cs`) is
  hooked into the single server-side fetch path
  (`ProjectsController.ListBacklogItems`, which the UI auto-loads on page
  open per ADR 0021): per item — mirror it, skip it when a task is
  already attached (idempotency), else create exactly one `TaskItem`
  with `BacklogItemId = item.Id` and `State = Created` when the project
  enables auto-create and the item's state matches `RequiredItemState`.
  The workflow comes from the existing resolution chain
  (`IProjectStore.ResolveWorkflowIdAsync`); an item without workflow
  wiring gets no task and is retried on the next refetch.
- **One task per item, enforced twice**: a unique index on
  `tasks.BacklogItemId` (NULLs are distinct in both providers) plus a
  409 in `TasksController.CreateTask` when the item already has a task.
- **Start behavior.** `StartMode.Automatic` calls the existing
  `IOrchestrationService.StartRunAsync(taskId)` right after creation and
  marks the task `Started` via
  `IRunPersistence.UpdateTaskStateAsync`; a `WorkflowInferenceException`
  or `InvalidOperationException` leaves the task in `Created` (the user
  can start it manually from the UI). `StartMode.Manual` only creates the
  task. The UI shows a per-item badge (`task created` / `task started`)
  with a Start button while `Created`.
- Both providers got a migration (`AddTaskAutomation`) adding the
  columns with backfill-safe defaults and the two unique indexes.

## Consequences

- Page loads now attach tasks as a side effect of listing items — the
  automation is pull-driven, there is no background poller. A backlog
  whose source is unreachable keeps its items and tasks untouched.
- Task rows grow (`State`, `BacklogItemId` unique index); the mirror
  update keeps `backlog_items` bounded to the remote items actually seen.
- Because unknown remote states degrade to Open, a source-side state that
  AgentFlowCode does not know cannot silently disable automation; it is
  treated as qualifying.
- Automatic start couples the listing call to a run start; a failing
  inference degrades to a created-but-not-started task with a note
  instead of failing the whole items request.

## Alternatives considered

- A separate link table `backlog_item_tasks`: rejected — mirroring into
  `backlog_items` already persisted the fetched rows' identity, so the
  extra table would only add a join for the same guarantee.
- A background poller (`BackgroundService`) instead of hooking the items
  endpoint: rejected for now — the UI auto-loads items anyway, and a
  poller would need scheduling, backoff and persistence of "seen" marks
  without adding user-visible value at this scale.
- Write-back of states to GitHub/Azure DevOps when a task starts or
  finishes: rejected — violates the read-only rule of ADR 0016/0019.
- Automatic as the default start mode: rejected — a run costs model
  calls; creating the task is free, so Manual is the safe default and
  Automatic is the project's explicit opt-in.