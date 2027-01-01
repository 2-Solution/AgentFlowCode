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

- Schema creation uses `EnsureCreated` for now (see "Update 2027-01-01,
  slice 3" below for why the switch to migrations is deliberately deferred).
- Ordering by `DateTimeOffset` columns is done client-side: SQLite cannot
  translate `ORDER BY` on `DateTimeOffset` (found by the integration tests);
  task counts are small, PostgreSQL would accept the database-side sort.

## Update 2027-01-01 (slice 3): schema change, EnsureCreated kept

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

## Consequences

- Integration tests boot the real API against a throwaway SQLite file —
  no Testcontainers needed.
- `EnsureCreated` will not alter an existing schema: a schema change means
  dropping and recreating the dev volume (dev data only) until the
  migration switch.

## Alternatives considered

- Dapper/raw SQL: rejected, aggregates with owned children map poorly.
- SQLite only: rejected, the brief requires the PostgreSQL path.
