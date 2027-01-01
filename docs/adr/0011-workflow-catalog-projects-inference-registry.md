# 0011 — Workflow catalog, project domain and the inference registry

- Status: Accepted
- Date: 2027-01-01

## Context

The first slice ran workflows straight from YAML files. To turn the engine
into a product, workflows must live in a catalog, real work must enter
through projects with repositories and backlogs, and agent nodes must bind
to configurable inference systems instead of hardcoded stubs.

## Decision Drivers

- Workflows are named, versioned assets with validation on every write
- Projects decide which workflow runs for which kind of work (ADR 0013)
- Credentials never reach the database (ADR 0012)
- The orchestration core stays free of EF Core and ASP.NET types (ADR 0001)

## Decision

Three application-level models above the engine, all persisted through
`IWorkflowStore`, `IProjectStore` and `IInferenceSystemStore` (EF Core,
SQLite in this slice):

- **Workflow catalog:** `WorkflowDefinition` keeps name, description,
  version and the YAML text. Every write validates the YAML with the
  workflow parser (ADR 0002); invalid definitions are rejected. Runs always
  load the workflow from the catalog — a task never carries YAML itself.
- **Project domain:** `Project` groups `ProjectRepository` and
  `ProjectBacklog` entities. Backlogs carry their source wiring
  (local / Jira / GitHub / GitLab) behind `IBacklogSource` (stub connectors
  in this slice) and relate to repositories of the same project.
- **Inference registry:** `InferenceSystem` maps a name to an
  OpenAI-compatible endpoint. Workflow YAML binds agent nodes to systems by
  name (`agent.inference`, `inference.default`); the registry resolves those
  names to configured endpoints at run time (ADR 0012 for the key handling).

## Consequences

- The API gains catalog and project endpoints; the Blazor UI edits all
  three models over those endpoints.
- The engine's executor resolves inference bindings through the registry
  (see `InferenceAgentExecutor`); a missing binding stops the run with a
  clear message instead of silently falling back to a stub.

## Alternatives considered

- File-based workflows: rejected — no concurrent editing, no versioning,
  no validation on write.
- Storing resolved inference endpoints in the workflow YAML: rejected —
  endpoints and keys are deployment facts, not workflow facts (ADR 0012).
