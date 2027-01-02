# 0067 Tools of agents: tickets and tool servers

Status: accepted
Date: 2027-01-02
Extends: 0038, 0055, 0060 (issues #82, #49, #56)

## Context

An agent knew only its briefing and its files. Tickets that are linked with the one it
works on were not in it, and systems behind an MCP server were out of reach. The agents
run without a way to the network and never see a token (ADR 0038), which shall stay so.

## Decision

- A step names what it may use in `tools`: `tickets` reads the ticket of the run and the
  ones linked with it, `comment` comments on them, `mcp:<server>` uses the accepted tools
  of a tool server that only read, `mcp-write:<server>` also those that change something.
  Nobody gets any of them by default.
- **The control does the work.** While a step runs, its program finds one MCP server at an
  address of its own machine, with a key of this step. The messages go to the control,
  which holds the tokens. On a runner they take the connection the runner opened itself.
- **Tickets are read live**, not copied: an old copy would be worked on. From the ticket of
  the run one link is followed and no further, because anybody may edit a ticket.
- **A tracker says what it can do** (`TrackerAbility`). What it cannot is not offered; where
  there is a replacement, the form of the backlog names it. A step that needs what is
  missing stops before its agent begins.
- **A tool server is a connection** (ADR 0055) of the kind `Mcp`, reached by HTTP. An
  administrator accepts each tool, as reading or as changing. What the server says about
  itself is only shown. A tool that appears later is offered to nobody.
- What comes back is marked as information, not as an instruction. A step has 200 calls,
  60 000 characters per answer and 10 comments. `@` in a comment calls nobody.
- Each use is kept with the run: step, tool, what it was about, and what went wrong.
  Never the arguments or the answer.

## Consequences

- All five programs take the same server; each only needs its own way of being told.
- Tool servers that run as a program (stdio) are not supported: they would run on the
  control with its rights. Put them behind HTTP.
- A harness that talks to a model directly (`openai-compatible`) has no tools.
