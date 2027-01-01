# 0015 — Directory picker: one read-only allow-listed root

- Status: Accepted; the picker was replaced by ADR 0058, the root stays
- Date: 2027-01-01

## Context

LocalGit repositories must be configurable in the UI. The API runs in
Docker and cannot see host paths, so free-text path input either fails in
the container or invites arbitrary host filesystem access. The operator
wants to pick the repository directory (for example
`/home/np/github/AgentFlowCode`) from the UI.

## Decision Drivers

- The API container must see the repos directory without write access
- The host must not be exposed beyond the repositories directory
- The picker works in plain server-rendered Blazor (no JS library)

## Decision

- **compose.yaml** mounts the host repositories directory read-only into
  the API container: `${REPOS_ROOT:-/home/np/github}:/workspace/repos:ro`.
- **The API serves exactly one allow-listed root** (`Filesystem:Root`,
  default `/workspace/repos` in the container; `/home/np/github` when
  running locally via `appsettings.Development.json`) through
  `GET /api/filesystem/directories?path=<relative-or-empty>`:
  - only relative paths below the root are accepted; absolute paths and
    any `..` segment are rejected with 400, unknown directories with 404;
  - symlinked directories that resolve outside the root are skipped;
  - the endpoint is read-only and never writes.
- **The UI** replaces the free-text location input for `localGit`
  repositories with a server-rendered directory picker (descend by click,
  `..` to go up, "Use this directory" stores the relative path under the
  root). GitHub/GitLab repositories keep the URL input.

## Consequences

- The stored repository location is a path relative to the configured
  root; the execution environment resolves it against the same root.
- A different host layout is one environment variable (`REPOS_ROOT`).
- The endpoint is intentionally minimal: no files, no search, no sizes.

## Alternatives considered

- A full file browser (files, sizes, free-text absolute paths): rejected —
  a bigger attack and maintenance surface for no current need.
- Typing absolute host paths: rejected — invisible and unreachable inside
  the container, and unvalidated host access.
