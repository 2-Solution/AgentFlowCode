# ADR 0043: Stages of a project, and who reaches them

Status: accepted (issue #42)

A workflow has to deploy and to look at the result. It must fit several projects,
so it cannot hold addresses, and no agent may come near the credentials.

- A project has stages in an order: name, kind (test or production), address, health
  address, and an address that answers with the running commit. A step names the
  stage (`stage: staging`).
- Ways: pipeline of the code host (GitHub workflow, GitLab, Azure), ssh, docker,
  kubernetes, or only an address. A pipeline gets `stage`, `commit` and `action`
  and uses the token of the repository. A command gets `STAGE`, `COMMIT`, `ACTION`.
- Commands run in the service `stages`, a container of its own. It alone has the
  credentials (file `stages.env`), no agents, and the worktrees read-only. It
  listens on a unix socket only the API can open. Each command sees the
  credential of its own stage and no other.
- Steps: `deploy`, `verifyStage` (waits until the stage answers and runs the commit),
  `rollback` (the last commit that passed there).

Rules, all in `StageRules`, whatever the workflow says:

- An approval counts when a signed-in person answered `approve` at a step with the
  role `approval`, and the implementer changed nothing since. A stage can name who
  may approve. Answers by default do not count.
- "Passed" means deployed there, looked at, and nothing failed in the end.
- Tests never run on production.
- Only administrators change stages: they hold commands and these rules.

Every deployment, check and way back is kept with its run, commit and approver.

Not chosen: commands in the API container (it has the database password) or in the
container of the agents (they would see the credentials).

## Setup

Write `stages.env` next to `compose.yaml`, for example `STAGING_KEY=` with the
private ssh key on one line, line breaks as `\n`. Name the variable at the stage.
A GitHub workflow needs `on: workflow_dispatch` with the inputs `stage`, `commit`
and `action`, and has to check out `commit`.
