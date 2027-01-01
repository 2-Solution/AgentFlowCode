# 0002 — Declarative YAML workflow format and the loader

- Status: Accepted
- Date: 2027-01-01

## Context

Workflows are defined in YAML so they are readable, diffable and renderable
in the UI. The Microsoft Agent Framework ships a declarative workflow loader
(`Microsoft.Agents.AI.Workflows.Declarative`) with its own YAML dialect.
AgentFlowCode additionally needs AgentFlow concepts the dialect does not
know: agent roles (architect / implementer / code-reviewer /
security-reviewer), a harness field per agent, review loops (a question
answer loops back to an earlier node) and question modes (auto / ask / pause).

## Decision Drivers

- YAML stays the single definition format
- The format must express AgentFlow concepts, not only MAF shapes
- Load errors must be actionable (collected, not first-fail)
- The graph must be renderable (mermaid) independently of the engine

## Decision

The format follows the MAF declarative dialect (`kind: Workflow`, `trigger`,
`actions` with `kind: InvokeAgent`, `question` blocks) extended with
`agent.role`, `agent.harness` and `question.loop` / `question.mode`.

Loader: a small own parser layer.

- `WorkflowYamlParser` (YamlDotNet) parses and validates the YAML into a
  `WorkflowDefinitionModel`, collecting all validation errors
  (`WorkflowParseException.Errors`) instead of failing on the first.
- `WorkflowGraphBuilder` turns the model into a `WorkflowGraph` (nodes,
  sequential edges, loop edges) for the UI and the mermaid export.
- `MafWorkflowFactory` builds the real MAF `Workflow` from the model with
  the core `WorkflowBuilder` API: one `Executor<FlowMessage, FlowMessage>`
  per action, a `RequestPort` for questions, a router executor with a
  switch (loop case back to the target, default case to the end executor).

The declarative package's loader was evaluated first: a spike proved
`DeclarativeWorkflowBuilder.Build` works with a custom
`ResponseAgentProvider` (no Foundry account needed). It was not used
because its object model is Responses/Foundry-shaped — actions are LLM
response calls, not arbitrary executor graphs — and cannot express roles,
review loops or question modes. Its dialect therefore remains the shape
guide, and the own parser accepts exactly the subset of it defined here.

### Amendment 2027-01-01: self-loops allowed

A `question.loop.target` may also name **the action itself** (not only an
earlier action): a review question on the planner ("plan ok?" — "revise")
loops back to the same node, which the AgentFlow default workflow needs.
The MAF engine executes the resulting short cycle correctly; the canvas
still rejects a connect gesture from a node to itself because the gesture
is redundant (the sequential edge already exists), but a declared
self-loop parses, validates, renders and runs.

### Amendment 2027-01-01: free-text questions

A `question` block **without** `choices` is a free-text question (ADR
0024): the run view shows an answer field, the answer is sent through the
same `RequestPort` response as a choice and feeds the node's conversation.
`default`, `loop` and `mode: auto` are rejected for a free-text question;
`mode` must be `ask` or `pause`. The writer round-trips the shape without
`choices`/`default`.

### Amendment 2027-01-01: recommended choice and free-text fallback

A `question` with `choices` may carry `recommended: <choice>` — the answer
the agent recommends — and `freeText: true`, which additionally accepts a
typed answer beside the choices (ADR 0029). `agentChoices: true` lets the
agent propose the options and its recommendation itself. `recommended` must be one of the
declared choices; both keys are rejected for a free-text question.

### Amendment 2027-01-01: parallel fork/join blocks

Concurrent branches are declared with a top-level `Parallel` block
(`kind: Parallel`, `branches` with at least two branch action lists).
The grammar rules, the fork/join graph mapping and the engine mapping
live in [ADR 0017](0018-parallel-grammar.md); this format section stays
the home of the sequential subset.

## Consequences

- One format for authoring, validation, rendering and execution.
- The engine boundary is the MAF core API; an upgrade of the declarative
  dialect may widen the accepted subset without touching the engine.
- The parser must be kept in sync with the samples and the `workflow-yaml`
  skill.

## Alternatives considered

- MAF declarative `DeclarativeWorkflowBuilder`: rejected, see above.
- C#-only workflow definitions (no YAML): rejected, the brief requires a
  declarative definition that is also rendered in the UI.
