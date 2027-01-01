# ADR 0049: Gemini CLI and OpenCode as coding agents

Status: accepted

Both are attached directly, like the other three (ADR 0034, 0038): one program per step,
headless, as a system user of its own in the agent container. A common protocol (ACP) was
left out as long as it is not clear that nothing gets lost with it. Both versions are
pinned in the image; what follows was measured with them and a stand-in for the model.

**A step gets only its tools.** All tools are denied, then reading allowed, then writing
and the shell if the step has them. Web tools and subagents stay denied. On top, the group
of the system user decides what can be written (ADR 0038): a shell does not open the
worktree of a step that only reads.

- Gemini CLI: policy files as `--admin-policy`, the highest level. The rule for the shell
  allows redirection and command substitution. Without that the program asks about every
  `>`, nobody answers, and an allowed command is denied.
- OpenCode: `OPENCODE_CONFIG_CONTENT`, for all agents and again for `build`, because the
  settings of an agent go before the general ones.

**The repository does not set the rules.** Its settings could start programs: hooks, tool
discovery, MCP servers.

- Gemini CLI takes locked settings only from a directory of root. So it runs in the
  container only; on a machine without it the program is reported as not available.
- OpenCode leaves the settings of the repository out (`OPENCODE_DISABLE_PROJECT_CONFIG`);
  `AGENTS.md` and `CLAUDE.md` are named to it. Version 1.19.6 still runs the plugins in
  `.opencode`, even with `--pure`. A step without shell is refused when there are any.

**OpenCode never chooses a model.** Without one it takes a free model hosted by its makers,
and the code would go there. So a model is required, only its provider is switched on, and
sharing and updates are off. The list of models is the one inside the pinned version: a
newer model of a provider needs a newer `OPENCODE_VERSION`.

**An own model server** with the interface of OpenAI, such as LocalAI, is `OPENCODE_BASE_URL`
plus the NAME of the variable with its key (`BaseUrlKeyVariable`, `LOCALAI_API_KEY` in the
image). The key itself never stands in the settings. Plain HTTP passes the proxy only to
`aipc-localai-engine:8080`; another server needs a line in `docker/agents/squid.conf`.

**Sign-in.** Gemini CLI: `agent-login gemini` with a Google account, or `GEMINI_API_KEY`,
which goes first. OpenCode: `agent-login opencode` for the provider of the model.

**Homes.** A volume from before does not get the new directories from the image, and root
may not give files away in the container. `agent-homes` lets each user make its own at the
start, before any agent runs.
