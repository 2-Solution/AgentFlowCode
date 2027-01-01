# 0020 — Project workflow assignment, repo-derived workflow preview and export as backlog task

- Status: Accepted
- Date: 2027-01-01

## Context

Workflows lived only in the global catalog (ADR 0011): a backlog item
resolved its workflow through the backlog wiring (ADR 0013) or the
backlog's default. Projects could not express their own workflow, and a
repository's conventions — agent guidelines, skills, CI pipelines — had no
path into a workflow definition. Writing a workflow back into a repository
was not an option either: repositories are read-only in this product
(the same hard rule as the GitHub backlog source, ADR 0016).

Two design decisions frame this ADR:

1. **Derivation is combined.** A deterministic heuristic scanner produces
   the draft; an optional LLM refinement step goes through the configured
   inference system (ADR 0011). The heuristics only extract what is
   realistically deterministically extractable — recognizable files and
   structure — never guesses beyond them. Without a configured inference
   system the heuristic draft stands alone and every LLM touchpoint
   degrades gracefully (no calls, no crash).
2. **Export does not write to the repo.** Exporting a workflow as agent
   guidelines creates a TASK in the project's backlog; the backlog wiring
   (ADR 0013) then processes it in a run.

## Decision Drivers

- A project may reference a catalog workflow (assignment) or own a
  project-scoped custom workflow; both resolve through one field
- Task creation must keep working unchanged for existing backlog wiring
  (item-type mappings stay the most specific rule)
- The scanner lives in the Application layer and reads through an
  injected file-system abstraction — never `System.IO` directly — and only
  below the allow-listed filesystem root (ADR 0015)
- The draft must round-trip through `WorkflowYamlParser` /
  `WorkflowYamlWriter` so the existing graph rendering and adoption path
  work without changes
- Schema changes go through EF migrations in both provider assemblies
  (ADR 0005)

## Decision

### Project workflow assignment

- `Project.DefaultWorkflowId` (nullable Guid, soft reference, no FK)
  stores the project's workflow assignment; it points at either a global
  catalog workflow or a project-owned custom workflow
  (`WorkflowDefinition.ProjectId` set). Both migrations add the columns
  and an index on `workflows.ProjectId`.
- **Resolution order for task creation** (implemented in
  `EfProjectStore.ResolveWorkflowIdAsync`, extending ADR 0013 minimally):
  1. backlog item-type mapping (most specific, unchanged);
  2. the project's own custom workflow > the project's default workflow
     assignment — both stored in `Project.DefaultWorkflowId`;
  3. the backlog's `DefaultWorkflowId` (the former ADR 0013 default);
  4. none → task creation is rejected as before.
- The custom workflow is created as a normal catalog entry scoped by
  `ProjectId`; deleting a project leaves project-scoped workflows in the
  catalog (soft references keep the task Restrict semantics intact).
- API: `PUT /api/projects/{id}/workflow-assignment` (Guid.Empty clears)
  and `POST /api/projects/{id}/workflow` (adopt, validates the YAML via
  the workflow loader, then assigns). UI: a workflow assignment control on
  the project detail page.

### Repo-derived workflow preview (deterministic scanner)

- `RepoWorkflowScanner` (Application, `IRepoFileAccess` port; the API
  implements the port over the ADR 0015 root with the same path rules as
  the directory picker: relative paths only, no `..`, symlinks outside the
  root skipped, read-only) maps **only** recognizable signals:
  - `.claude/skills/*/SKILL.md` — frontmatter `name` → agent role
    (strong);
  - `AGENTS.md`, `CLAUDE.md` (and `.cursor/rules/*.md(c)`) — guideline
    files → agent roles (strong);
  - pipelines with parseable structure — `.github/workflows/*.yml|yaml`
    job keys in declared order, `azure-pipelines.yml` stage/job names,
    `.gitlab-ci.yml` job keys (reserved keywords excluded); `Jenkinsfile`
    and `.azuredevops/` are recognized and reported but propose nothing
    (Groovy/extension manifests are not deterministically extractable);
  - weak structural hints — `docs/adr` → documentation-review stage,
    `CONTRIBUTING.md` → contribution gate (both labeled "weak" and placed
    last).
- Output: a `WorkflowSpec` draft (kind: InvokeAgent actions, harness
  `stub`, roles from skill/guideline names, capped at 12 actions with a
  report note) plus a derivation report listing the file, signal,
  strength and proposed action per signal. The draft round-trips through
  `WorkflowYamlParser` (validated before serving). The preview is **not
  persisted**; the UI shows it graphically (`GraphSvgExporter` graph) with
  "adopt as project workflow" and "export as backlog task" actions.
- API: `POST /api/projects/{id}/repositories/{repositoryId}/workflow-preview`
  (localGit repositories only; missing directories produce a report entry,
  not an error).

### Optional LLM refinement

- `IWorkflowRefiner` (Application) is the seam;
  `InferenceWorkflowRefiner` implements it over the inference registry
  (ADR 0011): no default system → returns `null` without any HTTP call;
  with one → sends draft YAML + report (file/signal/strength lines, never
  file contents), parses the answer through the workflow YAML parser, and
  degrades to `null` on any failure. Prompt and answer text are never
  logged (observability privacy).

### Export as backlog task

- `POST /api/projects/{id}/backlogs/{backlogId}/workflow-export` creates a
  `BacklogItem` of type `Task` titled "Maintain deterministic workflow
  guidelines: <name>" whose description embeds the workflow YAML; the
  backlog wiring (ADR 0013) processes it in a run. No repository or
  filesystem write happens anywhere in the export path.

## Consequences

- Resolution stays backward compatible: existing item-type mappings keep
  priority; the new tiers sit between the mapping and the backlog default.
- The scanner cannot produce an invalid draft (validated before serving)
  but can produce none at all ("no recognizable material") — the UI gates
  the actions on `hasDraft`.
- Project-scoped workflows remain visible in the global catalog list,
  marked "(custom)"; filtering them out of unrelated projects' selections
  is a UI-side concern for now.
- The LLM refinement is a pure quality pass: the deterministic draft is
  always complete and usable on its own.

## Alternatives considered

- **Hard foreign keys** for the project assignment and custom-workflow
  scope: rejected — cascades interact badly with task references
  (Restrict) and with catalog deletion; soft references keep the semantics
  explicit.
- **Pipeline stage inference for Jenkinsfile/`.azuredevops`**: rejected —
  Groovy and extension manifests are not deterministically parseable;
  guessing beyond the recognizable structure would violate decision 1.
- **Writing the guidelines into the repository on export**: rejected by
  the operator decision — repositories are read-only; the backlog task is
  the contract.
- **LLM-only derivation**: rejected by the operator decision — the draft
  must exist without any inference system configured.
