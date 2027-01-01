# ADR 0050: An agent sees only the worktree of its task

Status: accepted (issue #29), amends ADR 0038 and 0048

## Context

In the container of the agents all programs shared one group that could write every
worktree. A probe agent listed the runs, renamed the worktree of another one, read its
commits in the common copy of the repository, entered its directory through `/proc` and
ended its process. The container has no right to mount or to change owners, and should
not get one.

## Decision

**A group number per directory.** Each worktree and each copy of a repository has a
number derived from its name (`RunGate`). Git's side owns the directory and writes the
number into its access list; everybody else is out. The agent host starts a program
with the numbers of its own worktree only. No such group exists in the system, nobody
has to be changed into another owner, and the container needs no further capability.

- Inside the worktree all stays as it was: group 1700 may write. A second number lets a
  writing step write the top directory; a step that only reads gets neither.
- The number of the worktree is also the main group of the program. The kernel then
  refuses `/proc` (directory, open files, environment) between two programs of the same
  system user.
- The roots `/work/trees` and `/work/repos` can be entered but not listed or changed.
  At its start the API closes everything below them; opening a run opens its directories.

**A copy of the repository per run.** `<run>.git` is cloned from `<key>-source.git`, which
only git's side can read and no run writes to. Both are on one volume, so git links the
files instead of copying them, and a copy costs next to nothing.

**Work packages** (ADR 0048) have a number each, so they are apart like runs. They share
the copy of their run.

**Temporary files** go to `<worktree>.tmp` (`TMPDIR`), which is emptied after each program.

**Signals.** `docker/agents/confine` starts each program with a Landlock rule: no signals
and no abstract sockets to programs outside its step.

**Worktrees of the old layout** move when their run goes on: the commits and the git link
go to a new copy, the files stay where they are, also those not committed yet.

In bubblewrap mode (ADR 0034) the worktrees stay as they were. With `CloneRoot` set each
run has its own copy there, too.

## Considered

- A directory around each worktree with a group of its own: needs `CAP_CHOWN` and another
  layout, which the worktrees on existing volumes do not have.
- Names nobody can guess: they show up in `/proc`.
- A system user per run: could not read the sign-in of its agent.
- A container per run: needs the docker socket.

## What stays open

- **The home of an agent is shared** by all runs with the same agent, because the sign-in
  is there. What a program keeps in it, another run can read or change. Codex and Claude
  save no sessions; Copilot does. Check steps share one home as well.
- **Command lines are visible** to everybody in the container, and the numbers (not the
  content) of open files to the same system user. Copilot gets its briefing
  that way; Claude and Codex read it from the input.
- **`/tmp`, `/dev/shm` and ports on localhost are shared** for programs that do not follow
  `TMPDIR` or that open a port.
- Before Linux 6.12 the rule for signals does not exist: a program can then end one of
  another run with the same system user. That step fails; nothing is read.
- An agent reads all branches of the repository of its task, including branches of other
  runs once they were fetched into it. Packages of one run read each other's commits.
- A reading step could change files the same agent wrote before. It is noticed afterwards,
  as before.
- The volume needs access lists (ext4, xfs and btrfs have them), and the numbers need a
  docker without user namespace remapping. Otherwise the run fails; it is never open.

## Consequences

- API and agents must be updated together: an old agent host cannot enter the worktrees.
- Going back to an older version does not find runs that were moved or started since.
- `<key>.git`, the common copy from before, can go once no run of the old layout is left.
