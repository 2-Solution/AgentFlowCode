# ADR 0035: The system does the git work; a step gets only its tools

Status: accepted (issue #26)

## Context

Git work follows fixed rules. An agent that may push needs a token, can be
talked into misuse by a text it reads, and does the same thing differently each
time. Workflows differ in how much a person decides: the default workflow is an
example, others run without anybody.

## Decision

**System steps** (`kind: System`) work without a model:

| `run` | What it does |
|---|---|
| `checks` | runs `commands` in the worktree; the exit code decides |
| `openPullRequest` | pushes the branch of the run and opens one pull request, or keeps the open one |
| `awaitChecks` | waits for the checks of the code host, whatever runner they use |
| `mergePullRequest` | merges exactly the commit that passed |

`onFailure: <earlier step>` sends the output of a failed check back, at most
`maxLoops` times; without it the run ends. Put an approval step before a system
step where a person has to agree; leave it out for a fully automatic workflow.

The merge holds its rule by itself: it refuses a commit with a red check, and a
commit nobody checked, neither a `checks` step nor the host. The host gets the
commit id, so a later push cannot slip in.

**Tools** (`agent.tools`: `read`, `write`, `shell`). Default: the implementer has
all, everybody else reads and runs commands. Steps of a parallel block share one
worktree and never write.

**Sandbox.** Every agent and every check command runs in bubblewrap: the system
is read-only, home directories and `/run` are gone, only the worktree can be
written, and only by steps that may. The git directory is readable (`log`,
`diff`, `blame`) but not writable. The home of an agent holds its sign-in and
nothing else. After each step the system compares branch and commit.

**Code hosts.** GitHub, GitLab and Azure DevOps, found by the remote `origin`;
own servers are named in `PullRequests:Hosts`. The token comes from the
environment variable named at the repository (ADR 0012) and goes to git as a
variable of its process, never onto a command line or into the configuration.

## Consequences

- A reviewer cannot write, so tools that need to write into the source tree
  belong into a `checks` step.
- The sandbox does not limit the network: an agent needs its model. What it must
  not reach has to be closed by the network of its container (issue #29).
- Codex reads with its shell and cannot run without the tool `shell`.
