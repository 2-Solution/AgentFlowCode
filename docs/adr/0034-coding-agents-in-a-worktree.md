# 0034: Coding agents run as command line programs in a git worktree

- Status: Accepted
- Date: 2027-01-01

## Context

Issue #25: the only real agent was a chat completion without tools. Nothing was
written to a repository and nobody ran a test.

## Decision

- The harnesses `claude`, `codex` and `copilot` start the program headless.
  One class builds the command line of each and reads its answer
  (`HarnessCommand`); questions, findings and hand-overs use the same blocks as
  every other agent.
- Each run gets its own worktree and branch `agentflow/<run>` of the project's
  first local git repository. Work starts at the commit of the base branch.
- Only the implementer may change files. Its work is committed as a checkpoint,
  so reviewers read the real diff. A step that only reads and changes tracked
  files fails; an implementer that changes nothing fails.
- Each program runs in its own sandbox and never with all permissions. It gets
  the basic environment variables and those named in `PassEnvironment`, not ours.
- Off by default. Configuration: `CodingAgents:Enabled`, `WorktreeRoot`,
  `StepTimeoutMinutes`, `Harnesses:<name>:Command|Model|PassEnvironment`.

## Consequences

- The programs must be installed and signed in where the API runs. The API
  container has neither them nor git, and mounts the repositories read-only;
  where they run in the deployed stack is still open.
- Checked with stand-in programs in the real output formats, not yet with the
  real ones.
- Not done yet: pull request after "Ready for PR", cleaning up worktrees, the
  prompt of Copilot is visible in the process list.
