# Working on AgentFlowCode

Declarative agent-orchestration workflows on the Microsoft Agent Framework:
YAML defines agent roles, review loops and questions; the engine runs them,
the Blazor UI shows them live. Read `README.md` for the run commands and
`docs/adr/README.md` for the decisions, `docs/PRODUCT.md` for the direction and
the principles of the UI, `docs/OPERATIONS.md` before a deploy and
`docs/investigations/2027-01-lessons.md` for known pitfalls.

## Commands

- Build: `dotnet build ./AgentFlowCode.slnx`
- Tests (all four use xUnit v3 on the Microsoft.Testing.Platform runner,
  selected in `global.json`):
  - `dotnet test --project tests/AgentFlowCode.UnitTests` — parser,
    orchestration (real MAF engine, stub agents), ArchUnitNET layer rules
  - `dotnet test --project tests/AgentFlowCode.IntegrationTests` — real API
    host over the TestHost with a throwaway SQLite file
  - `dotnet test --project tests/AgentFlowCode.Web.Tests` — bUnit component
    tests
  - `dotnet test --project tests/AgentFlowCode.E2ETests` — API, web and a
    browser together (Playwright)
  - Which level a case belongs to and what makes a good one: skill `test`
- All tests at once: `tools/test.sh`; after a change of a tracker or code host also
  `tools/test-trackers.sh` (real servers, needs Docker)
- Warning scan: `tools/warnings.sh` (informational, never fails on
  findings; see ADR 0010)
- Run: `dotnet run --project src/AgentFlowCode.Api` (http://localhost:5000)
  and `dotnet run --project src/AgentFlowCode.Web` (http://localhost:5052)

## Architecture rules (enforced by ArchUnitNET, see ADR 0001)

- Domain depends on nothing; Application only on Domain; Infrastructure
  only on Application/Domain; Api not on Web; Web only on the Api layer.
- The orchestration core never references ASP.NET or EF Core types.
- Every change that adds a rule gets it enforced in
  `tests/AgentFlowCode.UnitTests/Architecture/`.

## Conventions

- **ADRs:** every decision that shapes the codebase gets a MADR record in
  `docs/adr/` (MADR format, English); link instead of repeating. The
  `adr` skill has the template.
- **Workflow YAML:** the format is defined in ADR 0002 and implemented by
  `WorkflowYamlParser`; sample workflows live in
  `src/AgentFlowCode.Application/SampleWorkflows.cs` and `samples/`. New
  syntax needs parser support, a validation rule, a graph mapping and a
  test. The `workflow-yaml` skill has the authoring rules.
- **UI:** consume only the design tokens from
  `src/AgentFlowCode.Web/wwwroot/app.css` (list in `docs/styleguide.md`);
  if CSS and styleguide disagree, adjust the CSS, not the spec.
- **Database:** schema changes go through EF migrations, one assembly per
  provider: run `dotnet tool run dotnet-ef -- migrations add <Name> --project
  src/AgentFlowCode.Migrations.<Assembly> --startup-project
  src/AgentFlowCode.Api` four times, with `AGENTFLOW_DB_PROVIDER` `Sqlite`,
  `Postgres` (assembly `Npgsql`), `SqlServer` and `MySql` (also for MariaDB),
  and any `AGENTFLOW_DB_CONNECTION` such as `Server=x;Database=x`. The API
  applies them at startup. All five databases work the same (ADR 0056): check
  with `tools/test-databases.sh`, which needs Docker.
- **Tests:** every reported bug gets a regression test in the same change
  (red without the fix, green with); orchestration tests run the real MAF
  engine — see `docs/DOCUMENTATION.md` §"Architecture decisions and tests".
- **Logging:** no prompt or answer text, keys or personal names in logs
  (see `docs/DOCUMENTATION.md` §"Observability privacy").

## Merge gate

- A change is merged only after a review by someone who did not write it;
  while one account works this repository, a self-review of the diff counts
  once the full test suite is green.
- Evidence before any "done": name the command and its output (the
  `verification-before-completion` skill), never the claim alone.
- Order of sources when rules disagree: the operator's direct request, this
  file, the machine-wide rules (`/etc/claude-code/CLAUDE.md`), the skills.
