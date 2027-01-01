# AgentFlowCode documentation

This document is the system documentation of AgentFlowCode: what the
components are, how they interact and which rules the code follows. Points
to the ADRs instead of repeating them.

## System overview

- **Web (Blazor Server)** — task list, create-task form with sample
  templates, run page with SVG graph, node cards, question modal and
  live event log. Talks to the API over HTTP and SignalR.
- **Api (ASP.NET Core)** — REST endpoints (`/api/tasks`, run and answer
  endpoints), the `/hubs/runs` SignalR hub, `/health`, Swagger in
  development. Starts runs via the orchestration service.
- **Application** — the core: YAML parsing and validation
  (`WorkflowYamlParser`), graph model and mermaid export
  (`WorkflowGraphBuilder`, `MermaidExporter`), the MAF workflow factory and
  the `OrchestrationService` that turns engine events into domain state.
- **Domain** — entities (`TaskItem`, `WorkflowDefinition`, `WorkflowRun`,
  `NodeRun`, `AgentQuestion`, `RunEvent`) and the state enums.
- **Infrastructure** — EF Core persistence behind the `IRunPersistence`
  port (SQLite default, PostgreSQL optional; ADR 0005).

Run lifecycle: `Pending → Running → (WaitingForUser | Paused) → Completed |
Failed`; node runs: `Pending → Running → (WaitingForUser) → Completed |
Failed`, with `Iteration` counting loop re-runs.

## Containers and configuration

- `compose.yaml` (repo root) is the dev stack: PostgreSQL 18, the API on
  host port 5100 and the UI on 5152; images are built from
  `src/AgentFlowCode.Api/Dockerfile` and `src/AgentFlowCode.Web/Dockerfile`
  (multi-stage, .NET 10 SDK/ASP.NET LTS images, non-root `app` user, see
  ADR 0005 for the database profile).
- Both hosts read their configuration from standard ASP.NET config, so every
  setting is overridable by environment variable:
  - `Database:Provider` / `ConnectionStrings:Postgres` pick the database
    (compose sets Postgres, `dotnet run` defaults to SQLite).
  - `Api:BaseUrl` is the address the UI uses for REST and SignalR
    (`src/AgentFlowCode.Web/Startup.cs`); compose sets it to
    `http://api:8080` (the service name), outside Docker it defaults to
    `http://localhost:5000`.
- The Web project references the Api project because the controllers, hub
  and contracts live there. Api is also a standalone executable host, so its
  `appsettings*.json` would clash with the Web ones on `dotnet publish`
  (NETSDK1152); the Web project sets `ErrorOnDuplicatePublishOutputFiles=false`
  and its own `appsettings.json` wins the copy.
- `System.Text.Json` is pinned to 11.0.1 in the Api project: the transitive
  11.0.0 (via Serilog.Settings.Configuration →
  Microsoft.Extensions.DependencyModel) carries high-severity advisories
  (NU1903).

## Architecture decisions and tests

How faults were found and fixed is written down in `docs/investigations/`,
newest: [live flow and default workflow](investigations/2027-01-live-flow-and-default-workflow.md).

Every architecture decision is an ADR in `docs/adr/`; start at
`docs/adr/README.md`.

### C# rules

The four aipc async-hygiene rules apply (ADR 0010): `CA1849`, `VSTHRD002`,
`CA2016`, `S108`, all warnings only. Run `tools/warnings.sh` to see the
current findings; fix them or justify them in a comment at the call site.

### Observability privacy

The same rules as aipc ADR 0082 apply to this repository:

- No prompt text, no answer text, no keys or tokens and no person's name in
  log messages, spans or metrics — identifiers only (node ids, run ids,
  question ids).
- Exceptions are logged with their type and message, never with payloads.
- The health check endpoint reports liveness only and is not recorded as a
  metric event.

### Test rules

- Tests are xUnit v3 on the Microsoft.Testing.Platform runner (see
  `global.json`); assertions with Shouldly, substitutes with NSubstitute,
  components with bUnit.
- **A regression test for every reported bug**: a test that is red without
  the fix and green with it, added in the same change. The two bugs the
  integration tests found in the first slice (SQLite `ORDER BY
  DateTimeOffset`; invalid choice answered 409 instead of 400) are covered
  by the unit and integration suites.
- Architecture rules are executable: the layer rules live in
  `tests/AgentFlowCode.UnitTests/Architecture/LayerArchitectureTests.cs`
  (ArchUnitNET), the workflow YAML validation rules in
  `tests/AgentFlowCode.UnitTests/WorkflowModeling/WorkflowYamlParserTests.cs`.
- The orchestration tests run the real MAF engine with stub agents (ADR
  0008) — no engine mock, so MAF upgrades are caught by the suite.

### Conventions

- Project language English for code, docs and identifiers.
- One home per rule: build and merge rules in `CLAUDE.md`, visual language
  in `docs/styleguide.md`, decisions in `docs/adr/`. This document links,
  it does not duplicate.
- The displayed application version (sidebar footer) is read once from the
  Web assembly's `InformationalVersion`; bump `<Version>` in
  `src/AgentFlowCode.Web/AgentFlowCode.Web.csproj` and nothing else.
