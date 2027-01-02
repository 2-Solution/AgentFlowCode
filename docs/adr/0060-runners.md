# 0060 Runners do the steps, a distributor chooses them

Status: accepted
Date: 2027-01-02
Extends: 0058 (issues #55, #92)

## Context

Steps of agents and checks ran only beside the control. A build that needs Windows or a graphics
card, or a code base that must stay in an office, needs another machine. ADR 0058 separates UI,
control and runner; this one says how control and runner work together.

## Decision

- **The control asks for a step, the distributor decides who does it.** The control knows only
  `IAgentProcesses`. The built-in runner is one of the choices.
- **The runner opens the connection** (HTTPS long poll), so nothing has to reach its machine. It
  registers with a code that works once within 30 minutes and gets a key of its own; the control
  keeps the hash. What goes over the line are CloudEvents (`agentflowcode.step.requested`, ...).
- **The files stay with the control.** A runner gets the state of the worktree as a git bundle and
  sends back what the step changed. It never gets a token of the code host, and a runner that is lost
  costs the step, not the run. A run stays on its runner as long as that one is there.
- **Labels** say what a runner has; its system (`linux`, `windows`) is always one. A step names what
  it needs (`needs: [windows, gpu]`). If nobody connected has it, the step waits, and the dashboard
  says for what. Everything else that is missing ends the step with the reason.
- **Three parts, one version.** `install/install.sh` and `install/install.ps1` install `control`, `ui` or
  `runner`, each in Docker or as a service (systemd, Windows). They build from the source of the
  version, so nothing has to be published. An installed control does no steps itself
  (`CodingAgents:BuiltIn=false`); `compose.yaml` keeps all parts on one machine with the built-in runner.
- As a service the control runs the commands of stages itself, so its process has their
  credentials. In Docker they stay in a container of their own (ADR 0043).
- Runners are Linux containers by default. Directly on Windows there is no sandbox; the installer and
  the page say so.

## Consequences

- The dashboard shows each runner with its work, or since when it is free or gone.
- Who removes a runner takes its key away at once; its steps start again elsewhere.
- Anybody with the key of a runner sees the code of the steps it is given. Labels are no protection:
  a runner that is not trusted should not be registered.

## Addition: stages a runner reaches (2027-01-02, issue #55)

- A stage can be reached by a runner that stands where it is (`Runner`, with a label such as `office`). Its
  commands run there like a step, in the code of the commit, which they can only read. Several labels are
  separated by commas, and one has to be its own: any runner has `linux` or `windows`.
- The credentials stay on that machine, in its `keys.env`. A command gets those it names as `STEP_...`.
- **A command whose runner was lost is not started again.** It may have been done; a person looks.
- In Docker the runner reaches only the hosts in its `allowed-hosts.txt`; those of the stage belong there.
- A repository on the disk of the server stays possible for administrators: it is the only way for code that
  has no server, and the runners get it like any other.
