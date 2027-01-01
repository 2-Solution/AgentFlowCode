# ADR 0038: Coding agents run in a container of their own

Status: accepted (issue #29), amends ADR 0034, amended by ADR 0050

## Context

A real run with Codex failed on the host: Ubuntu does not let the sandbox of
the program start inside ours. Measured in a container: bubblewrap starts only
with seccomp, AppArmor and the masked paths of Docker switched off, and a second
sandbox inside it not at all.

## Decision

The container is the sandbox, with the protection of Docker left on. The
sandboxes of the programs are off there, and only there (`contained` in
`HarnessCommand`).

- **Two containers, no common network.** The API sends a step through a unix
  socket in a shared volume (`AgentFlowCode.AgentHost`). Agents cannot reach API
  or database.
- **Out only through a proxy** with a list of hosts
  (`docker/agents/allowed-hosts.txt`).
- **Git stays in the API.** It works on a copy of the repository, one per run
  (ADR 0050), which the agents see read-only; the repository of the user is not touched. Git names its
  directory itself and ignores the link in the worktree.
- **One system user per agent** and one for check steps. None reads the sign-in
  of another or opens the socket. A step that only reads is not in the group that
  may write.
- **Sign-in** with a subscription: `docker compose exec agents agent-login
  claude|codex|copilot`, kept in the volume `agent-homes`. Or an API key in the
  environment of the host (`ANTHROPIC_API_KEY`, `CODEX_API_KEY`,
  `COPILOT_GITHUB_TOKEN`). Gemini CLI and OpenCode: ADR 0049.

On a machine without containers everything stays as in ADR 0034.

## Consequences

- Commands of an agent reach the allowed hosts, also code hosts. An agent holds
  no token of ours, but it can read its own sign-in.
- Runs at the same time are kept apart inside the container (ADR 0050).
- A process that leaves its process group survives its step until the container
  restarts.
- The result is a branch in the copy. It leaves through the pull request step, or
  with `git fetch` from the volume `agent-repos`.
- Tools a repository needs for its checks are added to the image.
