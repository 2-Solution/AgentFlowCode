# 0072 - Agents are signed in and let out on the page

- Status: accepted, amends ADR 0038 and 0053
- Date: 2027-01-02

## Context

Two things still needed a shell on the server: signing an agent in with an account, and adding the host of an
inference server to the list the proxy of the agents keeps (issue #65).

## Decision

**Sign-in.** The container of the agents starts `agent-login` in a terminal of its own, and the page shows what the
program says, its links, and a field for the code from the browser. We do not rebuild the sign-in of any
provider, so a new version of a program changes nothing here.

- Administrators only. One sign-in per program at a time, ended after 10 minutes.
- What the program says stays in memory. What a person types is neither kept, logged nor shown again.
- Claude Code, Codex, Copilot and Gemini CLI. OpenCode asks with a list for the arrow keys; it keeps the command.
- Copilot uses its device code: its other way waits for the browser at an address inside the container.
- A runner on a machine of its own is signed in there. Nothing connects to it (ADR 0060).

**Hosts.** When the proxy keeps an agent away from its inference server, the page offers the entry, and an
administrator confirms it. The control writes one file, `hosts.txt`, in a volume the proxy only reads; the proxy
looks at it every two seconds. An entry is scheme, host and port, nothing wider. The machine itself and the address
where clouds keep credentials are refused. The list of the repository (`allowed-hosts.txt`) stays as it is.

**Gemini CLI with an own inference server: no translator.** It speaks a protocol of its own. A translator would
be a program between agent and model that has to follow two protocols, tools and streaming included, for one of
five agents. Who needs it sets up a gateway that offers this protocol; the page already says so. The other four work
with an own server directly.

## Consequences

- An allowed host is open to everything that runs in the container, not only to one agent. The page says it.
- The file is the only place of the list: whoever loses the volume confirms again.
