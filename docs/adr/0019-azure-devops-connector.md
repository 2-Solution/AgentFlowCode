# 0019 — Azure DevOps connector: read-only work item backlog and repository source, cloud and Server

- Status: Accepted
- Date: 2027-01-01

## Context

The project must connect to Microsoft Azure DevOps — both Azure DevOps
Services (cloud) and Azure DevOps Server (self-hosted) — for backlogs and
repositories. Backlogs had a GitHub connector (ADR 0016) and stubs for
Jira/GitLab; repositories supported localGit/github/gitlab.

## Decision Drivers

- Read-only, hard rule: nothing is ever written to Azure DevOps (same
  property as the GitHub backlog source, ADR 0016)
- Credentials by env-var reference only (ADR 0012)
- No new dependency (System.Net.Http is enough)
- Cloud and self-hosted Server must both work with one source type
- Unreachable or misconfigured sources degrade to the "not connected"
  state pattern instead of failing requests

## Decision

### Backlog source

- `AzureDevOpsBacklogSource` (Application layer) lists the **open backlog
  work items** via the Azure DevOps REST API: a project-scoped WiQL query
  (`POST {instance}/{org}/{project}/_apis/wit/wiql?api-version=7.1`,
  selecting the open items of the requirement/bug/feature/epic type
  categories, excluding the `Closed`/`Done`/`Removed` states, ordered by
  `System.Id`) followed by a work items batch
  (`GET .../_apis/wit/workitems?ids=...&fields=System.Id,System.Title,
  System.State,System.WorkItemType,System.Description`). Only these two
  read requests exist; no work item update call anywhere in the codebase.
- **Addressing, two modes** on the backlog wiring:
  - **Cloud** (base URL empty): the project key addresses
    `org/project` or `org/project/team` against `https://dev.azure.com`.
  - **Server** (base URL set): the base URL must be an absolute http(s)
    URL to the instance/collection; the project key is `project` or
    `project/team` against that base URL.
  The create/update validation enforces the shape per mode (cloud key
  pattern, absolute http(s) base URL, Server key pattern).
- Each work item maps to a `BacklogItem`: `ExternalId = "AB#<id>"` (the
  Azure Boards link convention), title, `System.Description` as
  description. The work item type maps onto the wiring vocabulary of
  ADR 0013: `User Story` and `Product Backlog Item` → `Story`, `Bug` →
  `Bug`, `Feature` → `Feature`, `Issue` → `Issue`, everything else
  (Task, custom types, inherited-process variants) → `Task`, so a default
  workflow wiring keeps working without enumerating custom types.
- `TokenEnvVar` names an environment variable holding a personal access
  token (ADR 0012), sent as `Authorization: Bearer <value>`. A missing
  token works against the cloud only when the project is public; an
  Azure DevOps Server always needs a PAT.
- The api-version is pinned to one 7.x constant (`7.1`); Server 2022
  understands up to 7.x. A 404/BadRequest from the WiQL endpoint (unknown
  project, too-new api-version) reports `http_<code>` like any other
  non-2xx, not an error.

### Repository source

- `RepositorySourceType.AzureDevOps` joins localGit/github/gitlab. The
  location is `org/project/repo` (cloud) or an absolute clone URL
  (Server); `TokenEnvVar` is allowed. Repository locations stay pure
  references (used for task wiring/display), so this is an enum value plus
  validation and UI — no new behavior.

## Consequences

- Jira and GitLab remain stubs. The GitHub and Azure DevOps connectors
  share the same state pattern (`connected` / `misconfigured` /
  `unreachable` / `http_<code>`).
- The work item list is a snapshot on request; no sync into the database.
- Custom process states are not filtered beyond the common closed states;
  projects with exotic workflow states may need the WIQL tuning.

## Alternatives considered

- The Azure DevOps .NET SDK / client libraries: rejected — two read
  endpoints do not justify a dependency (consistent with ADR 0016).
- Mapping work item types 1:1 into `ItemTypeName`: rejected — the wiring
  keys on a small vocabulary (ADR 0013); unmapped types would silently
  fall to the default workflow anyway, so the mapping just normalizes the
  common cases.
- Writing anything back (work item state changes, comments): rejected —
  the integration is read-only by hard rule (ADR 0016 pattern).
