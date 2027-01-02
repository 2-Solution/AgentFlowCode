# Architecture decision records

MADR-format records, newest last. Every decision that shapes the codebase
gets one; cross-reference them instead of repeating.

| ADR | Decision |
|---|---|
| [0001](0001-architecture.md) | Five-layer architecture with ArchUnitNET enforcement |
| [0002](0002-declarative-yaml-format.md) | Declarative YAML workflow format and the loader |
| [0003](0003-maf-orchestration-runtime.md) | Microsoft Agent Framework as the orchestration runtime |
| [0004](0004-blazor-server-ui.md) | Blazor Server for the UI |
| [0005](0005-database-postgresql-sqlite.md) | EF Core with PostgreSQL and a SQLite fallback |
| [0006](0006-signalr-run-events.md) | SignalR for live run events |
| [0007](0007-human-in-the-loop-modes.md) | Human-in-the-loop: question modes auto / ask / pause |
| [0008](0008-agent-adapters.md) | Agent adapters behind the executor contract; stubs first |
| [0009](0009-ui-styleguide-tokens.md) | UI style as design tokens (Aspire-like dark first) |
| [0010](0010-csharp-architecture-rules.md) | Adopted C# architecture rules from aipc |
| [0011](0011-workflow-catalog-projects-inference-registry.md) | Workflow catalog, project domain and the inference registry |
| [0012](0012-credentials-by-env-reference.md) | Credentials by reference: env var names, never values |
| [0013](0013-backlog-workflow-wiring.md) | Backlog workflow wiring decides the workflow of a task |
| [0014](0014-workflow-canvas.md) | Workflow canvas: a third view over the structured spec |
| [0015](0015-directory-picker-allowlist-root.md) | Directory picker: one read-only allow-listed root for LocalGit locations |
| [0016](0016-github-backlog-source.md) | GitHub backlog source: read-only open issues, owner/repo project key |
| [0017](0017-sidebar-navigation.md) | Left sidebar navigation: icons, collapsible rail, mobile drawer |
| [0018](0018-parallel-grammar.md) | Parallel execution grammar: fork/join blocks mapped to MAF fan-out/fan-in |
| [0019](0019-azure-devops-connector.md) | Azure DevOps connector: read-only work item backlog and repository source, cloud and Server |
| [0020](0020-project-workflow-assignment-and-derivation.md) | Project workflow assignment, repo-derived workflow preview (heuristic + optional LLM refinement) and export as backlog task |
| [0021](0021-connection-dots-disclosure-forms.md) | Connection status dots, click-revealed create/edit forms and inline backlog items on the project page |
| [0022](0022-graph-edge-routing.md) | Graph SVG edge routing without overlaps: corridors, spread ports, headroom for loop arcs |
| [0023](0023-task-automation.md) | Project task automation: every issue becomes a task by default, required item state, manual/automatic start |
| [0024](0024-free-text-questions.md) | Questions: free text and choices coexist; answers feed the node conversation; approval demoted to a confirmation step |
| [0025](0025-live-run-canvas.md) | Live run canvas: one graph per view, layered no-wrap layout, camera follow (AgentFlow-inspired) |
| [0026](0026-canvas-interaction-fixes.md) | Canvas interaction fixes: cursor-anchored zoom, per-node dragging, active-element animation (issue #13) |
| [0027](0027-zbd-canvas-library.md) | All canvases on Z.Blazor.Diagrams instead of the hand-written canvas of ADR 0025 (issue #14) |
| [0028](0028-canvas-interaction-round-2.md) | Canvas interaction round 2 on Z.Blazor.Diagrams: delta-driven wheel zoom, page-claiming wheel listener, Fit/Follow never no-op (issue #16) |
| [0029](0029-option-questions-with-recommendation.md) | Option questions proposed by the agent, with a recommendation; free text is the fallback (issue #12) |
| [0030](0030-run-view-look.md) | The run page takes the look of AgentFlow on Blazor and Z.Blazor.Diagrams (issue #17) |
| [0031](0031-default-workflow-behaves-like-agentflow.md) | The default workflow decides and asks like AgentFlow's fixed workflow (issue #18) |
| [0032](0032-automatic-positions-and-saved-moves.md) | Cards are placed automatically in every workflow; moves are saved with the workflow (issue #22) |
| [0033](0033-run-dossier-and-hand-overs.md) | Every agent gets the facts of the run and a hand-over of each specialist (issue #24) |
| [0034](0034-coding-agents-in-a-worktree.md) | Coding agents run as command line programs in a git worktree (issue #25) |
| [0035](0035-system-steps-and-limited-tools.md) | The system runs checks, opens and merges pull requests; a step gets only its tools (issue #26) |
| [0036](0036-designer-selection-and-space.md) | Workflow designer: selection, standard zoom and use of the window (issues #31, #32, #33) |
| [0037](0037-step-catalog.md) | One catalog of step types: palette, icons, sensible next steps (issue #34) |
| [0038](0038-agent-container.md) | Coding agents run in a container of their own, sign-in by command (issue #29) |
| [0039](0039-run-journal.md) | A journal of steps: runs survive a restart, their context can be read (issues #30, #38) |
| [0040](0040-sign-in.md) | Everyone signs in: own users, LDAP and OIDC (issue #36) |
| [0041](0041-workflow-history.md) | Every saved state of a workflow is kept (issue #37) |
| [0042](0042-workflow-graph.md) | A workflow is a graph: decisions, failure edges, removable connections (issues #35, #39) |
| [0043](0043-stages.md) | Stages of a project, their rules, and the container that reaches them (issue #42) |
| [0044](0044-tests-and-design.md) | End-to-end tests, load tests, design, and the files a run leaves (issue #41) |
| [0045](0045-trackers-write.md) | Reading and writing trackers, and who may change a backlog (issue #27) |
| [0046](0046-backlog-workflows.md) | Workflows that work on a backlog (issue #40) |
| [0047](0047-review-and-notify.md) | Waiting for a review by a person, and notifications (issue #39) |
| [0048](0048-work-packages.md) | One implementer per work package, at the same time (issue #39) |
| [0049](0049-gemini-and-opencode.md) | Gemini CLI and OpenCode as coding agents |
| [0050](0050-run-isolation.md) | An agent sees only the worktree of its task (issue #29) |
| [0051](0051-page-pictures.md) | One picture per page: the start as a talk, the resources as things |
| [0052](0052-conversation-and-mcp.md) | Talk to the AI on every page, and the same tools over MCP |
| [0053](0053-model-access-and-live-pictures.md) | An agent and its model are two choices, shown as live pictures |
| [0054](0054-browser-tests.md) | Browser tests for the whole product |
| [0055](0055-connections.md) | Connections: set up once, shared, with people who take care |
| [0056](0056-databases.md) | SQL Server, MySQL and MariaDB besides PostgreSQL and SQLite |
| [0057](0057-more-trackers-and-code-hosts.md) | More trackers and code hosts, and an inbox for all others |
| [0058](0058-code-from-git-and-separate-runners.md) | Code comes from git repositories; control, distributor and runner are separate |
| [0059](0059-project-in-the-menu.md) | The menu keeps a project, and work stands apart from configuration |
| [0060](0060-runners.md) | Runners do the steps, a distributor chooses them |
| [0061](0061-work-that-changes-by-itself.md) | Branches, pull requests, tickets and runs are shown where the work is, as they change |
| [0062](0062-releases-from-the-app.md) | Releases are runs, also when a person starts them |
| [0063](0063-stage-types.md) | Stage types of all projects |
| [0064](0064-two-factor-sign-in.md) | Two-factor sign-in with an authenticator app |
| [0065](0065-events-start-workflows.md) | Events start workflows |
| [0066](0066-own-step-types.md) | Step types of your own |
| [0067](0067-tools-of-agents.md) | Tools of agents: tickets and tool servers |
| [0068](0068-processes.md) | Processes above the workflows, and recurring work |
| [0069](0069-the-ai-speaks-up.md) | The AI speaks up by itself, by rules of the person, and both share what they know (superseded by 0078) |
| [0070](0070-devices.md) | Devices are written down, and the server remembers since when something is away |
| [0071](0071-project-boards.md) | A project board of GitHub is a backlog |
| [0072](0072-agents-without-a-shell.md) | Agents are signed in and let out on the page |
| [0073](0073-several-languages.md) | The pages speak the language of the person |
| [0074](0074-team-channels.md) | Team channels are connections |
| [0075](0075-deploy-by-one-command.md) | One command brings a version live and takes it back |
| [0076](0076-one-place-per-runner.md) | Complete separation of runs is a runner with one place |
| [0077](0077-agents-directly-not-by-acp.md) | The agents are started directly, not by the Agent Client Protocol |
| [0078](0078-the-ai-answers-when-asked.md) | The AI answers when it is asked and keeps nothing about people |

Rules referenced by several ADRs live once: `docs/DOCUMENTATION.md`
(architecture and test rules, observability privacy), `docs/styleguide.md`
(UI tokens), `CLAUDE.md` (commands, layer rules, merge gate).
