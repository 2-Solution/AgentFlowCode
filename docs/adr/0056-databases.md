# 0056 - SQL Server, MySQL and MariaDB besides PostgreSQL and SQLite

- Status: accepted
- Date: 2027-01-01

## Context

AgentFlowCode ran on PostgreSQL, and on SQLite for tests and trying out (ADR 0005). Companies
often have one database they operate and back up, and it is not always PostgreSQL. The API
tests ran on SQLite only, so nothing tested the database that runs in production.

## Decision

- `Database:Provider` is `Sqlite`, `Postgres`, `SqlServer`, `MySql` or `MariaDb`; the
  connection string stands under the same name. An unknown name stops the start; before, it
  silently meant SQLite. PostgreSQL stays the one in `compose.yaml`.
- `DatabaseProvider` is the only place that knows the differences:
  - Text is compared with case everywhere. SQL Server and MySQL do not by default, and two
    people at an OIDC provider whose ids differ in case only would have been one.
  - SQL Server refuses a second way for a deletion to reach a table. Three relations do
    nothing there, and the stores clear them for every database.
- One migrations assembly per provider; MySQL and MariaDB share one. The new ones start with
  the model of today.
- `tools/test-databases.sh` runs all API tests on the four servers in throwaway containers,
  CI does too. SQLite stays for the quick run.

## Packages

- MySQL and MariaDB: `Microting.EntityFrameworkCore.MySql` (MIT), a maintained fork of Pomelo,
  which has no release for EF Core 10. The one of Oracle is GPL and does not support MariaDB.
  If the fork ends, only `DatabaseProvider` and the migrations assembly change.

## Not chosen

- **Oracle Database**: it stores empty text as NULL, which the model would have to work around
  in many places. Only when somebody needs it.
- **Only PostgreSQL**: simpler, but it asks everybody to operate one more database.

## Consequences

A change of the model needs four migrations; `DatabaseTests` fails when one is missing. Moving
data from one database to another is not offered. MySQL and MariaDB limit the name of the
database to 43 characters, because EF Core makes the name of a lock from it.
