# Running AgentFlowCode

How to set up, update, go back and look for faults. Settings are explained in
`compose.yaml`, the reasons in the ADRs named here.

## Services

| Service | Does | Reaches |
|---|---|---|
| `web` | UI | `api` |
| `api` | REST, live events, `/mcp`, runs, all git work | database, code hosts, models |
| `agents` | coding agents and check commands (ADR 0038, 0050) | allowed hosts through `agent-proxy` |
| `agent-proxy` | list of allowed hosts (`docker/agents/allowed-hosts.txt`, `squid.conf`) | internet |
| `stages` | deploys by SSH, Docker, Kubernetes (ADR 0043) | the stages |
| `postgres` | database | nothing |

## First start

1. Keys belong in a file outside the repository that only its owner can read, passed with
   `--env-file`. The database stores NAMES of variables, never keys (ADR 0012). A key that
   lives only in a running container is lost with the next deploy.
2. `docker compose up -d --wait`, then open the UI. The first administrator is created with
   the setup code from the log of `api`. Do that at once: until then the code is enough.
3. Register an inference server on the page "AI" ("Add"). The default one also answers in the conversation,
   so it has to support tools.
4. Add the agents there and choose how each reaches a model: one of these servers (no account
   needed), an API key, or the account of its provider, signed in once with
   `docker compose exec agents agent-login claude|codex|copilot|gemini|opencode`.
   The agents reach only what their proxy allows; for one on another host add it to
   `docker/agents/squid.conf`. The page tells when it is blocked (ADR 0053).
5. Connect the code host under "Resources" with a token that may write, and choose it at the
   repository of the project. Runs fetch, push and merge with it (ADR 0058).
6. Optional files next to `compose.yaml`, both ignored by git: `stages.env` (credentials of
   stages), `notifications.env` (e-mail for the step "Notify"; team
   channels are connected under "Resources", ADR 0074).

## On several machines

UI, control and runners can stand on machines of their own (ADR 0060); everything keeps the same
version. On Linux as root, on Windows (`install.ps1`, parameters as `-Control`) in a PowerShell
as an administrator:

```sh
S=https://raw.githubusercontent.com/2-Solution/AgentFlowCode/main/install/install.sh
curl -fsSL $S | sh -s -- control                                  # shows the setup code
curl -fsSL $S | sh -s -- ui --control http://server:5100
curl -fsSL $S | sh -s -- runner --control http://server:5100 --code CODE   # code: page Resources
```

- Docker is the default, `--service` makes it a service of the system (needs the .NET SDK 10).
  A runner that is a service **on Windows has no sandbox**: only for builds that need Windows, on a
  machine that is only for this.
- The same command again updates a part and keeps its settings. Control first, then the others.
  `--remove` stops it; what it stored stays. Before an update dump the database.
- Control with a database of its own machine: `DATABASE_CONNECTION=... install.sh control --database Postgres`.
- Keys stand in `keys.env` (and `stages.env`) in `/opt/agentflowcode-PART` or `C:\ProgramData\AgentFlowCode\PART`.
- All parts speak http. Put a server with a certificate before the control and the UI as soon as they
  are reached over a network you do not trust; a runner refuses http to a public address.
- A step names what it needs (`needs: [windows]`); without such a runner it waits, and the
  dashboard says for what.
- Workflows that start by events look every 30 seconds, at other servers every two minutes.
  `Events__Seconds` changes that; `0` switches them off (ADR 0065).

## Programs over MCP

The own settings (click on your name) create an access key and shows the command for Claude Code. Address:
`http://<host>:5100/mcp`. Outside a trusted network put HTTPS before it and set
`API_PUBLIC_URL`. Keys last 90 days and read only unless allowed more (ADR 0052).

## Update

```sh
tools/deploy.sh main --check   # builds, dumps, tries the migration on a copy; switches nothing
tools/deploy.sh main           # the same, then switches, checks, and goes back when a check fails
```

- It refuses while a run is active, and it always switches `api` and `agents` together (ADR 0050, 0075).
- Keys come from `~/.config/agentflowcode/env`, or from the file named with `--env-file`.
- Dumps, the log of a version that failed and the list of versions are in `~/.local/state/agentflowcode`.
- **Going back later**: `tools/deploy.sh VERSION` with an older version. When there was a migration in
  between, restore the dump from before it first; an older version does not know the new schema.
- With a database of your own (`DATABASE_PROVIDER`) dump it yourself and use
  `docker compose build`, then `docker compose up -d --no-deps --wait api web agents stages agent-proxy`.
- Parts on several machines are updated by their installer, see above.

## Good to know

- Built-in workflows are copied into an **empty** catalog only. A changed or new sample does
  not reach an existing installation; create or replace it there.
- "Attach tasks automatically" in a project creates a task for every open backlog item as
  soon as the project is looked at.
- Runs survive a restart (ADR 0039). An answer of the AI that is under way does not.
- A browser tab from before an update keeps its old scripts until it is loaded again. Styles
  and scripts carry their version in the address, so loading it once is enough.
- `dotnet AgentFlowCode.Api.dll` in the process list of the host may be the one in the
  container. Stop an instance by the process id it was started with, never by name.
- The file system of the worktrees needs access lists (ext4, xfs, btrfs).

## Step types of your own

Made on the page **Step types** (ADR 0066) by administrators and by people whose user has "may make
step types". They run where the agents run.

- A key for a script is a variable of the runner whose name begins with `STEP_`. Set it where the
  runner gets its environment: for the built-in one in the file `step-keys.env` next to
  `compose.yaml` (or where `STEP_KEYS_FILE` points), for others in the environment file the installer wrote. Then name it in the step type under **Keys**.
- Programs a script needs must be in the image or on the machine of the runner. Give such a runner a
  label and name it under **Runner must have**.
- Hosts a script reaches must be in `docker/agents/allowed-hosts.txt`.

## Tickets and tool servers for agents

A step uses them only where its workflow says so (ADR 0067); in the designer under **Tools of the agent**.

- **Tickets** need nothing but the backlog. Comments need a token that may write, and the backlog must
  be allowed to write into the tracker.
- **Tool servers** (MCP over HTTP) are connected under **Resources**. Then choose which of their tools
  agents may use; until then they get none. Workflows name a server by its name, so renaming it
  stops their steps until the name is changed there too.
- The server must be reachable from the service `api`. Agents never reach it themselves.
- What agents used is in the details of the run under **Tools**.

## Processes and recurring work

A process (**Configuration, Processes**) says which states tickets go through, what has to be true for
each way, and who works where (ADR 0068). A backlog chooses one in its form; without one nothing changes.

- Choosing a process for a backlog with tickets starts work at once where a way is taken by itself:
  `Continuous flow` takes every open ticket with a description, as many as the limit allows. Look at the
  plan first, or set the tickets to "a person does it".
- The chart and the tickets on their way are on the page **Process** of the project. A ticket that does
  not go on says why, there and on its own page.
- Several processes side by side need a backlog each, such as one for hotfixes.
- The file can be edited with help from its schema, `docs/schemas/process.schema.json`.
- `Processes__Seconds` (10) is how often it looks; `0` switches processes and recurring work off.

**Recurring work** is set up per project (**Configuration, Recurring work**). Its checks run where the
agents run, so a host they ask, such as `api.github.com` or the address of the original of a fork, must
be in `docker/agents/allowed-hosts.txt`. A check that fails makes no ticket and says what happened.

## Sign-in and hosts of the agents

- An administrator signs an agent in on the page **AI** (ADR 0072). The command does the same on the server:
  `docker compose exec agents agent-login claude`. OpenCode needs the command.
- Hosts allowed on the page are in the volume `agent-hosts`; the proxy reads them within seconds.

## Hints of the AI and devices

- The AI looks at facts by itself while somebody has the app open, at most every 15 minutes and only when
  something changed (ADR 0069). It asks the default inference server. `Hints__Minutes` changes that, `0` switches
  it off for everybody; each person can switch it off under **Your settings, Help from the AI**.
- What is recorded about a project is in **Configuration, Known facts**.
- The server asks stages, connections and devices every 5 minutes whether they answer (`Reach__Minutes`, `0` off;
  ADR 0070). An address of a device must be reachable from the service `api`.

## Faults

| Seen | Likely cause |
|---|---|
| Forms fail after a restart of `web` | volume `web-keys` missing: the keys for forms are new each time |
| The AI says the key was refused | variable empty in the container, or the name in the registry is another one |
| An agent cannot reach its model | the agent on the page AI offers to let it through (ADR 0072), or add the host to `allowed-hosts.txt` |
| Codex fails with its sandbox | it runs inside a second sandbox; agents belong into the container `agents` |
| OpenCode is refused in a reading step | the repository brings plugins in `.opencode`, which would run (ADR 0049) |
| "nothing checked" when merging | the code host has no checks; add a step "checks" with the commands of the project |
| "host key verification failed" by ssh | the server shows another key than before; if that is right, remove its line from `known_hosts` in the volume `agent-repos` |
| Plan, no changes in the repository | the step runs on a model, which has no files; give it a coding agent |

## Connections and their tokens

Code hosts, trackers and servers are set up on the page Resources (ADR 0055). Tokens entered
there are encrypted with the keys in the volume `api-keys`. Back up that volume together with
the database: without it the tokens are unreadable and have to be entered again. Keys of
servers stay variables of the service `stages`.

## Another database

Besides PostgreSQL the API runs on SQL Server, MySQL and MariaDB (ADR 0056). Set in the env file

```sh
DATABASE_PROVIDER=SqlServer   # or MySql, MariaDb
DATABASE_CONNECTION="Server=db.example.com;Database=agentflow;User Id=agentflow;Password=..."
```

The user has to be allowed to create tables; the database is created when it is missing and the
user may do that. The service `postgres` still starts, but is not used. Data is not moved from
one database to another.

## Tickets from a system without a connector

Add a connection "Other system" with a long token, then a backlog with that source; its form
shows the address. The system, or a tool such as n8n, posts each ticket (ADR 0057):

```sh
curl -X POST http://server:5100/api/projects/PROJECT/backlogs/BACKLOG/inbox \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"id": "T-1", "title": "Slow page", "description": "...", "type": "Bug", "labels": ["ui"], "state": "open"}'
```

`state` is `open`, `inProgress`, `done` or `closed`. The same id changes the same ticket.
