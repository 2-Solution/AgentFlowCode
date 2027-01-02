# 0076 Complete separation of runs is a runner with one place

Status: accepted
Date: 2027-01-02
Extends: 0050, 0060 (issue #29)

## Context

ADR 0050 keeps the worktrees of runs apart but left some things shared between runs **at the same time** in
the container of the agents: `/tmp`, `/dev/shm`, ports on localhost, visible command lines, signals before
Linux 6.12, and the home of an agent. Closing each of them in one container needs rights to mount or
to make namespaces, which this container must not have: an agent that breaks out of its step would
have them, too.

## Decision

- **Nothing is shared by who is alone.** A runner (ADR 0060) is a container of its own. With one place
  (`install.sh runner --slots 1`) it does one step at a time; several such runners do several runs at once.
  `BUILT_IN_RUNNER=false` in the environment of `compose.yaml` leaves all steps to them.
- **Between steps the container is swept.** As soon as no step is at work, programs that were left running
  are ended, and the files of agents and checks in `/tmp` and `/dev/shm` go. Somebody who is signing an
  agent in at that moment is left alone. This holds for the built-in runner as well.
- A runner gets the state of its run only (ADR 0060), so there an agent reads neither the branches
  of other runs nor the packages beside its own.
- **Copilot gets its briefing from the input**, like Claude and Codex, and no longer on its command line.

## What stays

- **The home of an agent is shared by the runs on one runner**, one after the other, because its
  sign-in is there. What a program keeps in it, a later run can read. Who cannot accept this for a project
  gives it a runner of its own, with a label its steps ask for.
- Several steps at once in one container share what ADR 0050 names, as before. That is the default of
  `compose.yaml`: enough for the projects of one team that trusts its repositories.

## Considered

- A home per run with a copy of the sign-in: the programs renew their sign-in and write it back, and two
  copies make each other invalid.
- Landlock rules for files: programs that use `/tmp` by name, among them .NET, would fail.
- A container per step, started by the API: needs the docker socket.
