# 0016 — GitHub backlog source: read-only open issues

- Status: Accepted
- Date: 2027-01-01

## Context

Backlogs (ADR 0011) had a local source and connector stubs for Jira,
GitHub and GitLab that reported "not connected yet". The AgentFlowCode
project itself works on GitHub issues, so the first real connector is
GitHub — read-only.

## Decision Drivers

- Read-only: no issue creation, comments, labels or webhooks — the
  repository is never written to
- Credentials by env-var reference only (ADR 0012)
- No new dependency (System.Net.Http is enough)
- Unreachable or misconfigured sources degrade to the "not connected"
  state pattern instead of failing requests

## Decision

- A `github` backlog addresses the repository as **`owner/repo` in the
  project key**; the base URL is optional and defaults to
  `https://api.github.com` (a self-hosted or proxied API base can be set).
  The create/update validation enforces the `owner/repo` form.
- `GithubBacklogSource` (Application layer) lists **open issues** via
  `GET /repos/{owner}/{repo}/issues?state=open` with
  `Accept: application/vnd.github+json` and a User-Agent header. Pull
  requests (which the endpoint also returns) are filtered out.
- Each issue maps to a `BacklogItem`: title, body as description,
  `ExternalId = "#<number>"`, item type `Issue` (the ADR 0013 wiring keys
  on item types). The issue URL is not persisted — the domain has no
  field for it and nothing consumes it yet.
- `TokenEnvVar` names an environment variable (ADR 0012); when set and
  non-empty the request carries `Authorization: Bearer <value>`. A missing
  token is fine for public repositories.
- Failures (network, non-2xx, bad configuration) return
  `BacklogItemsResult(Connected: false, State: ...)` with states
  `misconfigured`, `unreachable`, `http_<code>` — mirroring the
  "not connected" pattern of the stubs.

## Consequences

- Jira and GitLab remain stubs; the factory now has one real remote
  connector as the template.
- The source is a snapshot on request; no sync, no mirror of items into
  the database.

## Alternatives considered

- Octokit: rejected for now — one read endpoint does not justify a
  dependency (the task's constraint, and consistent with keeping the
  dependency graph small).
- Mirroring GitHub issues into the local item store: rejected — write
  amplification and a second place to keep consistent; read-through is
  enough for wiring tasks to workflows.
