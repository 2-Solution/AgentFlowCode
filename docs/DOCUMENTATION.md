# AgentFlowCode documentation

This document is the system documentation of AgentFlowCode: what the
components are, how they interact and which rules the code follows. Points
to the ADRs instead of repeating them.

- [PRODUCT.md](PRODUCT.md): what it should become and the principles behind it.
- [OPERATIONS.md](OPERATIONS.md): set up, update, go back, look for faults.
- [investigations/](investigations/): how faults were found, what we learned.

## System overview

- **Web (Blazor Server)** - start page as a talk, tasks, run page with the live
  canvas, projects with backlogs and stages, workflow designer, resources, AI.
  The layout is static, the pages are interactive. Talks to the API over HTTP
  and SignalR.
- **Api (ASP.NET Core)** - REST endpoints, the `/hubs/runs` SignalR hub, sign-in
  (ADR 0040), the AI of the app and `/mcp` (ADR 0052), `/health`, Swagger in
  development.
- **AgentHost** (`src/AgentFlowCode.AgentHost`) - runs in the container of the
  agents and starts programs the API asks for over a unix socket (ADR 0038).
- **Application** - the core: YAML parsing and validation, the graph model
  (ADR 0042), the MAF workflow factory, the `OrchestrationService` that turns
  engine events into domain state, system steps, prompts and hand-overs.
- **Domain** - entities and the state enums.
- **Infrastructure** - EF Core persistence (ADR 0005), trackers and code hosts,
  coding agents and worktrees, stages.

Run lifecycle: `Pending → Running → (WaitingForUser | Paused) → Completed |
Failed`; node runs: `Pending → Running → (WaitingForUser) → Completed |
Failed`, with `Iteration` counting loop re-runs.

## Containers and configuration

- `compose.yaml` (repo root) is the whole stack, see
  [OPERATIONS.md](OPERATIONS.md): PostgreSQL 18, the API on host port 5100, the
  UI on 5152, agents, their proxy and stages. Api and Web are built from
  `src/AgentFlowCode.Api/Dockerfile` and `src/AgentFlowCode.Web/Dockerfile`
  (multi-stage, .NET 10 SDK/ASP.NET LTS images, non-root `app` user, see
  ADR 0005 for the database profile).
- Both hosts read their configuration from standard ASP.NET config, so every
  setting is overridable by environment variable:
  - `Database:Provider` / `ConnectionStrings:<Provider>` pick the database: Sqlite,
    Postgres, SqlServer, MySql or MariaDb (ADR 0056)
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

How faults were found and fixed is written down in `docs/investigations/`:
[lessons of January 2027](investigations/2027-01-lessons.md) and
[live flow and default workflow](investigations/2027-01-live-flow-and-default-workflow.md).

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
  components with bUnit, the whole product in a browser with Playwright
  (ADR 0054). Writing a case: `.claude/skills/test/SKILL.md`.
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
