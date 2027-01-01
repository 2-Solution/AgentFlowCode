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

- Schema creation uses `EnsureCreated` in this first slice; the migration
  workflow is documented in CLAUDE.md for later slices.
- Ordering by `DateTimeOffset` columns is done client-side: SQLite cannot
  translate `ORDER BY` on `DateTimeOffset` (found by the integration tests);
  task counts are small, PostgreSQL would accept the database-side sort.

## Consequences

- Integration tests boot the real API against a throwaway SQLite file —
  no Testcontainers needed.
- `EnsureCreated` will not alter an existing schema; the switch to
  migrations must happen before the first schema change after this slice.

## Alternatives considered

- Dapper/raw SQL: rejected, aggregates with owned children map poorly.
- SQLite only: rejected, the brief requires the PostgreSQL path.
