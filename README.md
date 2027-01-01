# AgentFlowCode

Declarative agent-orchestration workflows on top of the [Microsoft Agent
Framework](https://learn.microsoft.com/agent-framework/) (MAF): a workflow is
a small YAML document describing agent roles, review loops and the questions
an agent may ask a human; the engine runs it, the Blazor UI shows it live.

First slice: stub agents (deterministic, no LLM or CLI calls), so the whole
pipeline — definition, engine, human-in-the-loop, live UI — is verifiable
without any model.

## Stack

- .NET 10 (LTS), C#, Blazor Server
- Microsoft Agent Framework (`Microsoft.Agents.AI.Workflows` 1.29.0) as the
  workflow runtime
- EF Core: PostgreSQL (Npgsql) with a SQLite fallback for single-user runs
- SignalR for live run events, Serilog for logging, Swagger for the API
- xUnit v3 (Microsoft.Testing.Platform), Shouldly, NSubstitute, bUnit,
  ArchUnitNET

## Layout

```
src/AgentFlowCode.Domain          entities: TaskItem, WorkflowRun, NodeRun,
                                  AgentQuestion, RunEvent, states
src/AgentFlowCode.Application     workflow YAML parser, graph model, MAF
                                  workflow factory, orchestration service
src/AgentFlowCode.Infrastructure  EF Core persistence (SQLite / PostgreSQL)
src/AgentFlowCode.Api             REST + SignalR hub, Swagger, health
src/AgentFlowCode.Web             Blazor Server UI (tasks, run graph,
                                  question modal, live event log)
tests/…                           unit, integration, web (bUnit) tests
samples/                          ready-to-use workflow YAMLs
docs/adr/                         architecture decision records
```

## Run it

Prerequisites: .NET 10 SDK (10.0.4xx).

```sh
dotnet build ./AgentFlowCode.slnx            # build everything
dotnet run --project src/AgentFlowCode.Api   # API on http://localhost:5000
dotnet run --project src/AgentFlowCode.Web   # UI on http://localhost:5052
```

- API: Swagger UI at <http://localhost:5000>, health at `/health`, SignalR
  hub at `/hubs/runs`.
- UI: create a task from a sample workflow (e.g.
  `samples/architect-implementer-reviewer.yaml`) and watch the run graph,
  statuses and events update live.
- Database: SQLite by default (`agentflow.db` in the API directory). For
  PostgreSQL run the API with `--environment Postgres` or set
  `Database:Provider=Postgres` and the `ConnectionStrings:Postgres` value.

## Tests

```sh
dotnet test --project tests/AgentFlowCode.UnitTests          # parser, orchestration, architecture rules
dotnet test --project tests/AgentFlowCode.IntegrationTests   # API end-to-end (TestHost + SQLite file)
dotnet test --project tests/AgentFlowCode.Web.Tests          # bUnit component tests
```

`dotnet test` runs on the Microsoft.Testing.Platform runner (selected via
`global.json`), which xUnit v3 requires on the .NET 10 SDK.

## Workflow YAML

```yaml
kind: Workflow
id: arch-impl-review
title: Architect -> Implementer -> Reviewer
trigger:
  kind: OnTaskCreated
actions:
  - kind: InvokeAgent
    id: code-reviewer
    title: Code Reviewer
    agent:
      name: code-reviewer
      role: code-reviewer
      harness: stub
    question:
      prompt: Approve the implementation?
      choices: [approve, revise]
      default: approve
      mode: ask        # auto | ask | pause
      loop:
        choice: revise
        target: implementer
        maxLoops: 3
```

See `docs/adr/0002-declarative-yaml-format.md` for the format and the loader,
and `.claude/skills/workflow-yaml` for authoring rules.

## Conventions

`CLAUDE.md` holds the build/test commands, the layer rules and the merge
gate; `docs/DOCUMENTATION.md` the architecture and test rules; `docs/adr/`
every decision; `docs/styleguide.md` the UI tokens.
