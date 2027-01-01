# 0053 - An agent and its model are two choices, shown as live pictures

- Status: accepted
- Date: 2027-01-01
- Amends: 0049 (OpenCode), 0051 (page pictures), 0052 (AI page)

## Context

Each coding agent was tied to the account of its maker, and OpenCode to
settings in `compose.yaml`. None of that is needed: the programs accept other
model servers. The pages AI and Resources explained with comic figures what the
users, mostly software engineers, know; agents nobody had set up stood next to
those at work; the account page showed every form at once.

## Decision

- **Model access is chosen per agent** in the app (`agent_access`, administrators
  only): a registered endpoint, the account of the provider, or an API key.
  Without a choice the server takes what it finds, as before.

  | Agent | Interface it needs from an endpoint |
  | --- | --- |
  | Claude Code | `/v1/messages` |
  | Codex | `/v1/responses` |
  | GitHub Copilot, OpenCode | `/v1/chat/completions` |
  | Gemini CLI | `/v1beta/models/...:generateContent` |

- **Keys stay where they are** (ADR 0012): the database has the name of the
  variable. With an endpoint the program gets the key of that endpoint and none
  of a provider; without a key it gets a filler, or it would send the sign-in of
  its home there.
- **The app finds out what an endpoint speaks.** It posts a body no server can
  read: 400 means the interface exists, 404 that it does not. No model starts.
- **The agents must reach the endpoint**, which is a separate question from the
  API reaching it. It is asked from their container, through their proxy.
- **AI** shows which work runs on what and where the data goes, **Resources** the
  topology. Both are components without a page around them, so the conversation
  shows the same live picture (`show`), and a click leads to the page.
- "Private address" is what we know of an endpoint in the network; whether the
  server behind it passes requests on, we do not.
- **Pages are calm.** A page shows the state. What is not set up is offered under
  "Add". Details and forms open in a panel at the side when asked for.

## Consequences

- An endpoint on a new host has to be allowed in the proxy
  (`docker/agents/squid.conf`); the page says so when it is not.
- Gemini CLI needs an endpoint or a gateway with Google's interface. Translating
  it ourselves is possible and not built.
- Agents over ACP cannot be connected yet (issue #50).
- The marks of the programs are trademarks; they only name them (`NOTICE`).
