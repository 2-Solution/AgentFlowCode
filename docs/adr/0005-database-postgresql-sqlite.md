# 0005 — EF Core with PostgreSQL and a SQLite fallback

- Status: Accepted
- Date: 2027-01-01

## Context

Runs, tasks, node runs, questions and events must be persisted. The single
user case (local run, tests) and the server case (PostgreSQL) differ in
operations budget.

## Decision Drivers

- PostgreSQL as the production database (project standard)
- Tests must run without containers
- One persistence implementation for both

## Decision

EF Core 10 with `IDbContextFactory<AgentFlowDbContext>` (fresh context per
call, singleton-safe repository). Provider selected by configuration
(`Database:Provider`): `Sqlite` (default, `agentflow.db`) or `Postgres`
(Npgsql). Enums are stored as strings; child collections (node runs,
questions, events) are owned by the `WorkflowRun` aggregate and saved
through it.

- Schema creation used `EnsureCreated` in the first slices; since the
  2027-01-01 migration switch (see below) it is `Database.Migrate()`.
- Ordering by `DateTimeOffset` columns is done client-side: SQLite cannot
  translate `ORDER BY` on `DateTimeOffset` (found by the integration tests);
  task counts are small, PostgreSQL would accept the database-side sort.

## Update 2027-01-01 (slice 3): schema change, EnsureCreated kept — superseded by the migration switch below

The slice-3 domain model (workflow catalog, inference systems, projects with
repositories and backlogs — ADR 0011) is the first schema change since the
first slice, and CLAUDE.md asked for the switch to EF migrations at exactly
this point. Decision after weighing both options: **`EnsureCreated` stays,
migrations are deferred** until the schema stabilises.

- The schema is still moving slice by slice; every change would mean a new
  migration plus keeping two provider migration sets (SQLite and Npgsql
  need separate migration assemblies) in sync — cost without benefit while
  the model is exploratory.
- The dev data is disposable: the dev PostgreSQL volume is reset on schema
  changes (`docker compose down -v` / `docker volume rm`), test databases
  are throwaway SQLite files. No environment holds data that must survive a
  schema change.
- The switch to migrations remains mandatory before the first productive
  deployment and is recorded in CLAUDE.md. At that point SQLite support
  will either get its own migration assembly or be demoted to
  `EnsureCreated`-only test/dev use.

## Update 2027-01-01 (late slice 3): switched to EF migrations

The slice-3 schema changes landed while `EnsureCreated` was still in place;
once the catalog schema (ADR 0011) and the backlog wiring (ADR 0013) were
settled, the deferred switch was executed the same day:

- Schema creation is now `Database.Migrate()` at API startup, with the
  `InitialCreate` migration in the per-provider migrations assemblies.
- `dotnet ef` is a local tool (`dotnet tool run dotnet-ef`, manifest in
  `dotnet-tools.json`); `Microsoft.EntityFrameworkCore.Design` is a
  PrivateAssets reference of the Api.
- One migrations assembly per provider (`AgentFlowCode.Migrations.Sqlite`,
  `AgentFlowCode.Migrations.Npgsql`): provider-specific model annotations
  make a shared snapshot impossible (an SQLite snapshot raises
  `PendingModelChangesWarning` under Npgsql and vice versa, caught live in
  the Docker stack). `UseSqlite`/`UseNpgsql` point at their assembly via
  `MigrationsAssembly`; a design-time factory
  (`AgentFlowDbContextFactory`) reads `AGENTFLOW_DB_PROVIDER`
  ("Sqlite" default, "Postgres") and `AGENTFLOW_DB_CONNECTION` so each
  set can be generated and applied independently. A schema change means
  running the `migrations add` command once per provider project.
- New schema changes are made as additional migrations; `EnsureCreated` is
  gone from the codebase.
- Startup runs the migration with full EF validation: a first live attempt
  against PostgreSQL crashed with `PendingModelChangesWarning`, which was
  traced to a stale Docker image (the Api Dockerfile's restore stage did
  not copy the new migrations projects, so the build failed silently and
  compose reused the old single-snapshot image) — not to the per-provider
  setup. With fresh images both providers validate clean; if a future
  change hits this warning, it means a real missing migration.

## Consequences

- Integration tests boot the real API against a throwaway SQLite file —
  migrations apply there exactly as in production; no Testcontainers needed.
- Schema changes no longer require dropping the dev volume; `Migrate()`
  applies pending migrations on an existing database at startup.

## Alternatives considered

- Dapper/raw SQL: rejected, aggregates with owned children map poorly.
- SQLite only: rejected, the brief requires the PostgreSQL path.
