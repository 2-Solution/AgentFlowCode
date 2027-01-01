# 0058 - Code comes from git repositories; control, distributor and runner are separate

- Status: accepted; the separate runner is decided here and not built yet
- Date: 2027-01-01
- Replaces the directory picker of ADR 0015; its one allowed root stays

## Context

A run used the first local directory of its project. Repositories at a code host could be
entered, but no run ever used them, and a directory could not have a connection. A directory
also exists on one machine only, while runs should work on several.

## Decision: code

- A run gets its code from a **git repository**: at a code host through a connection (the
  normal case), or "Other Git repository" by https or ssh. Directories without git are not
  supported. Git is the only version control until somebody needs another.
- An administrator may name a repository on the server itself, by its path below
  `Filesystem:Root`. Nobody else may, and a link out of that directory is refused.
- The repository names its default branch. A task may start from another one
  (`TaskItem.BaseBranch`); the change goes back to the branch it came from.
- One token per connection fetches, pushes, opens and merges. Git gets it in its environment for
  one command; it is never in an address, a copy or a log, and follows no redirect. By ssh the token is a
  private key. The first host key a server shows is kept, another one later is refused.
- Every run has a clone of its own from a shared copy. A resumed run needs no network.
- Without pull requests the system pushes the branch, reviewers compare the branches, and the
  system merges in a temporary repository. It pushes only when the target still stands where
  it was; a collision is an error a person solves.
- The pull request is open **before** the review. Reviewers are told the branches and judge
  that difference. A merge is refused when a step changed files after the last review, and, as
  before (ADR 0035), when nothing checked the commit.
- A new project has no repository until somebody names one.

## Decision: who does what

| Part | Does | Knows |
|---|---|---|
| UI | pages | the API |
| Control | walks through the workflow, asks people, talks to trackers and code hosts | database, connections, tokens |
| Distributor | finds a runner for a step | what runners there are and what they can do |
| Runner | fetches code, runs agents, commands and deployments | the one step it was given |

- The distributor belongs to the control: both need the state of all runs. They are separate
  modules with a fixed interface between them.
- **A runner always has a container or machine of its own**, also on a laptop. It does what a
  language model decides, so it must not share a place with the database and the tokens. What matters
  is enforced outside the model: the system commits, pushes and merges, each step has its
  tools, and the network goes through a list of allowed hosts. Wrong code is not stopped by a
  container but by checks, reviews and approvals.
- A runner opens the connection to the control, never the other way round.
- A run stays on one runner if it can. Otherwise its state travels as a git branch.
- A workflow says what a step needs, not which machine.
- There is **one version with everything in it**; a setting at the start says which parts run.
- Installers for the UI, the control and the runner, each for Linux and Windows. Isolation is built on
  Linux, so a runner on Windows normally is a Linux container; directly on Windows it is for
  builds that need Windows, and isolated less.

The line is drawn in the code already: what does the work asks `IGitRemotes` for the code. An
architecture test keeps connections and code hosts out of it.

## Not chosen

- **Draft pull requests.** Not every host and plan has them, and each names them differently.
- **Two editions**, a small and a large one: everything would be built and tested twice.
- **Distributor and runner together**: with two runners there would be two distributors.

## Consequences

- Repositories at a code host now need a token that may write. Existing local repositories go
  on working as before.
- `REPOS_ACCESS=rw` lets the system merge into repositories on the server itself; the default is
  read-only.
- `tools/test-trackers.sh Gitea` runs a ticket up to the merge on a real server.
