# AgentFlowCode

Declarative agent-orchestration workflows on top of the [Microsoft Agent
Framework](https://learn.microsoft.com/agent-framework/) (MAF): a workflow is
a small YAML document describing agent roles, review loops and the questions
an agent may ask a human; the engine runs it, the Blazor UI shows it live.

Steps are done by coding agents (Claude Code, Codex, GitHub Copilot, Gemini CLI,
OpenCode) in a container of their own, by a model, or by the system itself (git,
pull requests, checks, deploys). Stub agents answer without any model, so
definition, engine, questions and UI can be tried without one.

People talk to the AI on every page; programs reach the same tools over MCP.
Where this is going: [docs/PRODUCT.md](docs/PRODUCT.md). What works only on paper
so far is in the open issues.

## Stack

- .NET 10 (LTS), C#, Blazor Server
- Microsoft Agent Framework (`Microsoft.Agents.AI.Workflows` 1.29.0) as the
  workflow runtime
- EF Core: PostgreSQL, SQL Server, MySQL or MariaDB; SQLite for trying out and tests
- SignalR for live run events, Serilog for logging, Swagger for the API
- xUnit v3 (Microsoft.Testing.Platform), Shouldly, NSubstitute, bUnit,
  ArchUnitNET

## Layout

```
src/AgentFlowCode.Domain          entities: TaskItem, WorkflowRun, NodeRun,
                                  AgentQuestion, RunEvent, states
src/AgentFlowCode.Application     workflow YAML parser, graph model, MAF
                                  workflow factory, orchestration service
src/AgentFlowCode.Infrastructure  EF Core persistence (five databases, ADR 0056)
src/AgentFlowCode.Api             REST + SignalR hub, Swagger, health
src/AgentFlowCode.AgentHost       starts programs in the container of the agents
src/AgentFlowCode.Web             Blazor Server UI
tests/…                           unit, integration, web (bUnit), browser (Playwright) tests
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
  `Database:Provider=Postgres` and the `ConnectionStrings:Postgres` value;
  the same with `SqlServer`, `MySql` and `MariaDb` (ADR 0056).

## Run in Docker

First start, updates, going back and faults: [docs/OPERATIONS.md](docs/OPERATIONS.md).

Everything on one machine is `compose.yaml`; for UI, control and runners on
several machines, also Windows, there are [installers](docs/OPERATIONS.md#on-several-machines).

The stack is `compose.yaml` at the repository root: PostgreSQL 18, the API, the
Blazor UI, the coding agents with their proxy and the stages; ports of the host
(5000/5052 are occupied by other services; the stack uses **5100/5152**).

```sh
docker compose build
docker compose up -d      # postgres -> api -> web start in dependency order
docker compose logs -f    # follow the logs
docker compose down       # stop (data stays in the postgres-data volume)
```

| Service  | Host port | Inside the container | What you get                     |
|----------|-----------|----------------------|----------------------------------|
| api      | 5100      | 8080                 | REST + SignalR, health, Swagger (Production mode: Swagger is off) |
| web      | 5152      | 8080                 | Blazor UI                        |
| postgres | —         | 5432                 | only on the compose network      |

- API health: `curl http://localhost:5100/health`; UI: <http://localhost:5152>.
- The API runs with `Database__Provider=Postgres` and the connection string
  via `ConnectionStrings__Postgres` (dev password `CHANGE_ME`, never reuse
  a real one); data persists in the named volume `postgres-data`.
- The UI reaches the API through the service name — the base URL is the
  config value `Api:BaseUrl`, overridable with `Api__BaseUrl` (set in
  `compose.yaml` to `http://api:8080`).
- Back to SQLite (outside Docker): `dotnet run --project src/AgentFlowCode.Api`
  uses `Database:Provider=Sqlite` by default; inside a container switch
  `Database__Provider=Sqlite` and drop `ConnectionStrings__Postgres`.
- Each image is a multi-stage build on `mcr.microsoft.com/dotnet/sdk:10.0` /
  `aspnet:10.0` and runs as the image's non-root `app` user (uid 1654).

## Tests

```sh
tools/test.sh                                                # all four, side by side
tools/test-trackers.sh                                       # the connectors on real Gitea, Forgejo, Redmine and OpenProject (Docker)
tools/test-databases.sh                                      # the API tests on PostgreSQL, SQL Server, MySQL and MariaDB (Docker)
dotnet test --project tests/AgentFlowCode.UnitTests          # parser, orchestration, architecture rules
dotnet test --project tests/AgentFlowCode.IntegrationTests   # API end-to-end (TestHost + SQLite file)
dotnet test --project tests/AgentFlowCode.Web.Tests          # bUnit component tests
dotnet test --project tests/AgentFlowCode.E2ETests           # the whole product in a browser
```

How to choose the level and write a good case: `.claude/skills/test/SKILL.md`.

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

A question **without** `choices` expects a typed free-text answer (ADR
0024): omit `choices`, `default`, `loop` and `mode: auto`; the run view then
shows an answer field instead of choice buttons.

```yaml
    question:
      prompt: What is your understanding of the requirements?
      mode: ask
```

The default question shape is a **choice question with a recommendation**
(ADR 0029): the workflow names the answer the agent recommends and may accept
a typed fallback.

```yaml
    question:
      prompt: How should billing stay reversible?
      choices: [soft-delete, feature-flag, hard-delete]
      recommended: soft-delete
      freeText: true
      mode: ask
```

The default workflow (`samples/agentflow-default.yaml`) uses three more
settings (ADR 0031):

```yaml
    question:
      agentChoices: true   # the agent asks its own option questions, or none
      byFindings: true     # the reviews before the step decide; asks only when the loops are used up
      loop:
        feedback: true     # typed feedback takes the loop
```

See `docs/adr/0002-declarative-yaml-format.md` for the format and the loader,
and `.claude/skills/workflow-yaml` for authoring rules.

## Conventions

`CLAUDE.md` holds the build/test commands, the layer rules and the merge
gate; `docs/DOCUMENTATION.md` the architecture and test rules; `docs/adr/`
every decision; `docs/styleguide.md` the UI tokens.
