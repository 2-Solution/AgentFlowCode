# 0018 — Parallel execution grammar: fork/join blocks in the workflow YAML

- Status: Accepted
- Date: 2027-01-01

## Context

The YAML grammar (ADR 0002) is strictly sequential: actions form one
chain, loops jump back to earlier actions. AgentFlow's default workflow
runs two independent reviews — code review and security review — after
the implementer, and running them one after the other wastes latency:
the two agents do not depend on each other. The grammar needs a way to
declare concurrent branches without giving up the single declarative
format.

## Decision Drivers

- One format for authoring, validation, rendering and execution — no
  parallel-only side format
- The canvas stays editable: forks must be addable, editable and
  removable through the same structured spec
- Backward compatibility: every existing sequential workflow parses,
  renders and runs exactly as before
- Concurrency comes from the engine, not from threads of our own: the
  mapping must use the MAF fan-out/fan-in primitives
- Load errors stay collected, not first-fail

## Decision

### Grammar

A `Parallel` block is a top-level action with `kind: Parallel`, an `id`,
a `title` and a list of `branches`; each branch is an ordered list of
the same agent actions the chain already knows:

```yaml
actions:
  - kind: InvokeAgent
    id: implementer
    agent:
      name: implementer
      role: implementer
      harness: stub
  - kind: Parallel
    id: review-fork
    title: Reviews
    branches:
      - - kind: InvokeAgent
          id: code-review
          agent: { name: code-review, role: code-reviewer, harness: stub }
      - - kind: InvokeAgent
          id: security-review
          agent: { name: security-reviewer, role: security-reviewer, harness: stub }
  - kind: InvokeAgent
    id: consolidate
    agent: { name: consolidate, role: consolidate, harness: stub }
```

Validation rules (collected by `WorkflowYamlParser`):

- at least two branches (a single branch is a sequential chain, not a
  fork) and every branch non-empty;
- action ids globally unique — branch members live in the same id space
  as top-level actions;
- loop targets may reference earlier top-level actions and the action
  itself (ADR 0002 amendment);
- inside a branch, a loop must not cross the branch boundary or jump
  forward past the fork — it targets an earlier action of the same
  branch or the action itself;
- branch members are not addressable from outside their branch.

### Graph mapping

`WorkflowGraphBuilder` keeps the sequential edges for workflows without
a `Parallel` block (byte-identical to the pre-0018 graphs, covered by a
regression test). When a block is present it maps the structure to the
fork/join shape:

- the parallel action itself becomes one node (`Role: "parallel"`);
- a **fork fan-out edge** runs from the parallel node to each branch
  head;
- a **join edge** runs from each branch tail to the successor of the
  parallel block;
- loop edges are unchanged (see the branch rules above).

### Engine mapping

`MafWorkflowFactory` maps the same structure to MAF primitives:

- the parallel action gets a `FanOutExecutor` (a real graph node with
  the action id) and `WorkflowBuilder.AddFanOutEdge` wires it to every
  branch head executor;
- each branch tail fans into a `FanInExecutor` (id
  `<forkId>#join`) via `AddFanInBarrierEdge`; the join buffers one
  message per branch and emits a single combined message when all
  branches reported — until then its `HandleAsync` returns `null`, so
  the engine forwards nothing downstream and the join successor runs
  exactly once;
- question-less branch tails join through the barrier; branch tails
  with a question report their answer through the question router as
  before;
- the join successor is the next top-level action, or `end` when the
  block is the last one.

Concurrency comes from the MAF in-process engine: within one superstep
the targets of a fan-out edge are delivered concurrently
(`Task.WhenAll` over the receiver tasks). Two practical constraints
were probed against the 1.29.0 sources and hold for the mapping:

- handlers must yield asynchronously; an executor that blocks
  synchronously prevents the second delivery task from starting;
- the `Concurrent` execution environment requires cross-run
  share-capable executors and is not usable for this mapping — the
  default environment already delivers fan-out targets concurrently.

### Canvas and run graph

- `GraphSvgExporter` marks the fork node with `graph-node-fork` and the
  label "parallel fork: branches split and rejoin" plus a `(∥)` title
  marker.
- `WorkflowCanvas` renders the fork as a card with
  `canvas-node-fork` and the branch count, draws the split and rejoin
  edges, and the editing ops handle parallel edges: nodes can be
  removed from branches (a branch that runs empty is dropped, a fork
  with fewer than two remaining branches is unwrapped — its remaining
  branch is inlined at the fork position), connect gestures that touch
  branch members are rejected, and new node ids stay unique across
  branches. The canvas does **not** gain self-loop support (ADR 0002
  amendment applies to declared loops only, not to gestures).

## Consequences

- The sample `agentflow-default` is now a faithful port of AgentFlow's
  `default_workflow.py` (see `samples/agentflow-default.yaml` and
  `SampleWorkflows.AgentFlowDefault`): ARCHITECT → REQUIREMENTS_GATE →
  ORCHESTRATOR → IMPLEMENTER → parallel { CODE_REVIEW, SECURITY_REVIEW
  } → CONSOLIDATE (question "Changes needed?" loops back to the
  IMPLEMENTER, max 3 loops) → FINAL_ARCHITECT → READY_FOR_PR.
- **Seeding/migration note:** samples are seeded insert-only (only when
  the catalog is empty). A live database keeps the previously seeded
  row with the old flattened YAML. After deploying this change, update
  the stored workflow once via the YAML editor (open it, save it — the
  editor round-trips the new grammar) or re-seed with an empty catalog.
- The parser must be kept in sync with the samples and the
  `workflow-yaml` skill (amended).

## Alternatives considered

- Branches as separate top-level sections with a `join` keyword:
  rejected — it splits one construct into two and makes validation of
  branch boundaries harder.
- Implicit parallelism (run all question-less independent actions
  concurrently): rejected — invisible concurrency in a declarative
  format is surprising and unrenderable.
- Own thread fan-out around the engine: rejected — the engine owns
  execution; duplicating scheduling would fight the superstep model.
