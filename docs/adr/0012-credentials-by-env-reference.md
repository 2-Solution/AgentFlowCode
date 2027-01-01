# 0012 — Credentials by reference: env var names, never values

- Status: Accepted
- Date: 2027-01-01

## Context

Projects wire real sources (Jira, GitHub, GitLab) and inference systems
(OpenAI-compatible endpoints). Both need access tokens. The database must
never store a token: the store runs in the pipeline, is backed up and is
the least protected long-lived surface.

## Decision Drivers

- No secret value ever in the database, logs or API responses
- Credentials must work across containers without schema changes
- The inference executor needs the key at call time

## Decision

Entities store the **name** of an environment variable only
(`TokenEnvVar`, `ApiKeyEnvVar`), never a value. At call time the executor
reads the value from the process environment; a missing variable fails the
run with a message that names the variable, not the key.

- `ProjectRepository.TokenEnvVar` / `ProjectBacklog.TokenEnvVar` — backlog
  and repository source access.
- `InferenceSystem.ApiKeyEnvVar` — inference endpoints; the agent executor
  puts the resolved key into the client's auth header per request.

## Consequences

- Rotating a token is an environment change, not a data change.
- The API can echo credential configuration safely (names only).

## Alternatives considered

- A secrets table encrypted with a key from configuration: rejected — the
  key would live next to the data it protects, and backups become a risk.
- Vault/secret manager integration: deferred; the env-reference indirection
  keeps that swap local to the resolution points.
