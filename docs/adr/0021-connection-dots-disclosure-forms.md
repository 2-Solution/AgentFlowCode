# 0021 — Connection status dots, click-revealed create forms and inline backlog items

- Status: Accepted
- Date: 2027-01-01

## Context

Live user feedback on the project page (issue #7): the inline "Add …"
forms were permanently visible, backlogs and repositories could not be
edited after creation, a connected GitHub backlog hid its imported items
behind a per-backlog "Items" button, and no row showed whether its
external connection actually works.

## Decision Drivers

- Server-rendered Blazor only — no new JavaScript
- Tokens-only styling (ADR 0009); status is never color-only
- Reuse the backlog source state machine (ADR 0016: `connected`,
  `misconfigured`, `unreachable`, `http_<code>`) instead of inventing a
  second state vocabulary
- The state dots must refresh on every page load without heavy probes

## Decision

- **Click-revealed create forms** (since ADR 0053 in the panel at the side). A `SectionDisclosure` component
  (`src/AgentFlowCode.Web/Components/Shared/SectionDisclosure.razor`)
  wraps every layout-level create/edit form: the form renders only after
  the "New …" toggle is clicked and collapses again after submit or
  cancel. The same component instance serves the edit case: the row's
  Edit button loads the existing values into the form fields and opens
  the disclosure. Applied to the project, repository, backlog, item and
  wiring forms on the project page, the new-project form (Projects), the
  new-workflow form (Workflows) and the new/edit inference-system form.
- **Settings always editable.** Backlog rows and repository rows get an
  Edit action. Backlogs reuse `PUT /api/projects/{id}/backlogs/{bid}`
  (the endpoint cleared the default workflow on `Guid.Empty`, so the edit
  form always sends the loaded value explicitly); repositories gained
  `PUT /api/projects/{id}/repositories/{rid}` in the UI via the new
  `ApiClient.UpdateRepositoryAsync`. The project workflow assignment
  (ADR 0020) stays re-editable through its select. The create path of
  `POST /api/projects/{id}/backlogs` now honors `DefaultWorkflowId` —
  it was silently dropped before.
- **Items visible without extra clicks.** The project page auto-loads
  every backlog's items on page init (`GET .../backlogs/{bid}/items`)
  and renders them in a per-backlog block below the backlog table —
  external id, type, title, description. Each item carries a
  "Create task" action that calls `POST /api/tasks` with the item id; the
  workflow comes from the ADR 0013 wiring (never from the request), and
  the block names that path explicitly. The former "Items" button became
  a "Wiring" button that opens the per-backlog workflow-wiring card.
- **Connection status dots.** A `ConnectionDot` component renders a dot
  plus the state text: `connected` → green (`--status-completed`),
  `misconfigured`/`unreachable`/`http_<code>` → red (`--status-failed`),
  everything else (`not_connected_yet`, `not_checked`, not yet loaded) →
  neutral gray (`--status-pending`). Backlog dots read the state that
  the auto-loaded items call already returns — zero extra requests.
  Repository rows get a dedicated lightweight probe,
  `GET /api/projects/{id}/repositories/{rid}/state`: localGit checks that
  the configured directory exists below the allow-listed root (ADR 0015,
  read-only through `IRepoFileAccess`), while github/gitlab/azureDevOps
  repositories are pure references (ADR 0019) with no connector to probe
  and report `not_checked`. A missing directory is the state
  `unreachable`, not an error. Both dictionaries treat a missing entry as
  "not checked", so the dots are gray until their load completes.
- The status-dot styles reuse the existing status tokens; `app.css`
  carries the new `.conn-dot*`, `.section-disclosure`,
  `.subsection-label` and `.backlog-items-block` rules in one isolated,
  merge-friendly section.

## Consequences

- A project page load issues one items request per backlog (for the
  GitHub connector one API call each, ADR 0016; for Azure DevOps two,
  ADR 0019) plus one directory-existence check per localGit repository.
  Acceptable for the expected backlog counts; cache if projects grow
  many remote backlogs.
- Editing a backlog re-sends its full configuration; the source type may
  be changed by edit, which matches the PUT semantics.
- The gray state of stub connectors (Jira, GitLab) honestly reports
  "not checked" rather than pretending a health check ran.

## Alternatives considered

- A dedicated `GET .../backlogs/{bid}/state` probe endpoint: rejected —
  the items call already carries the state, so a second endpoint would
  only double the requests per page load.
- Caching probe results across page loads: rejected for now — the user
  asked for dots that reflect the live state on load; staleness would
  defeat the point at this project's scale.
- Expanding items on click instead of auto-load: rejected — the reported
  bug was exactly that items were invisible without extra clicks.
