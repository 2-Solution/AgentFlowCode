# 0075 One command brings a version live and takes it back

Status: accepted
Date: 2027-01-02
Extends: 0005, 0050 (issue #53)

## Context

Images were built and switched by hand, after a list in `docs/OPERATIONS.md`. A step that is left out
shows only when something is wrong, and the way back was the same kind of list. The repository is
public, so no runner of our own may listen to it: a pull request from a fork would run there.

## Decision

- **`tools/deploy.sh [version]` does the whole list, on the machine itself.** A person starts it, or a
  stage of the project (ADR 0043). GitHub never reaches the machine, and nothing deploys by itself.
- **Nothing is switched before everything else worked:** no run is active, the images are there, the
  database is dumped, and the new version has migrated a copy of it without losing tasks, runs,
  workflows, projects or users. `--check` ends there.
- `api` and `agents` are switched together (ADR 0050). Then both have to be healthy, the API has to refuse
  who is not signed in, and the numbers have to be the same.
- **Otherwise it goes back by itself:** the images and the `compose.yaml` of the version before, and the
  dump when the schema has changed. The database the new version left is kept under the name
  `failed-TIME`, so what was written in between can still be looked up.
- Images carry the commit as their version; `latest` is the one that is live.
- **CI builds the versioned images after a merge into main**, on machines of GitHub. It publishes
  them only when the variable `PUBLISH_IMAGES` of the repository is `true`. `--pull` then takes them
  instead of building. The image of the agents is always built where it runs, because it holds programs
  of other providers.

## Consequences

- `tools/try-deploy.sh` tries all of it in CI, with a version that breaks after its migration.
- Only the PostgreSQL of `compose.yaml` can be dumped this way. With a database of your own its backup
  and its way back are yours.
- Dumps stay in `~/.local/state/agentflowcode`; nothing removes them.
- `api` answers nothing for some seconds during the switch. Runs that wait for a person go on afterwards
  (ADR 0039).
