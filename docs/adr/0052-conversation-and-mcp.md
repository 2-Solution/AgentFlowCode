# 0052 - Talk to the AI on every page, and the same tools over MCP

- Status: accepted
- Date: 2027-01-01

## Context

Everything was done by forms. People want to say what they need, on any page,
and see the thing the AI talks about. Programs such as Claude Code should reach
AgentFlowCode as well. Two ways in must not become two sets of rules.

## Decision

- **One list of tools** (`AppTools`). A tool is an action of our own API, called
  with the token of the person (`ToolRunner`). Checks, rights and the names in
  histories are those of the app; nothing is written twice. Since 2027-01-02
  the configuration is in it as well (see the update at the end).
- **The conversation** uses the default inference system. Reading happens at
  once. What changes something becomes a **suggestion**: the system, not the AI,
  writes what it would do, looks up what each id stands for, checks a workflow
  and shows its changed lines. Only the yes of the person runs it, once.
  So text in a ticket cannot make the AI change anything by itself.
- The AI can put **live parts of the app** into its answer (`show`) and ask
  several things as "1 of 3" (`ask_person`).
- **Where:** the start page is the conversation. Everywhere else it opens at the
  side from a button in the menu. Closed it takes no room; open it makes room
  beside the page, and lies over it on small screens. It knows the page.
- The conversation belongs to one person, is kept in the database until they
  start a new one, and never appears in a log.
- **MCP** at `/mcp` of the API (Streamable HTTP, no session state). Programs use
  an **access key** of a person: only its hash is stored, it reads only unless
  the person allows more, lasts 90 days, and opens nothing but `/mcp`. A new
  password ends all keys. For people from a directory or OIDC provider a key
  rests when they did not sign in for 30 days. Programs answer questions of a
  run but **never give approvals**: that is for a person who looked.
- **One page "AI"** instead of two: who can work on code, which models can
  think, and which programs may come in. `/agents` and `/inference-systems`
  lead there.

## Consequences

- The model needs to support tools. What the AI reads for an answer goes to the
  inference system; with one in the house it stays there.
- An answer may take up to five minutes. A restart of the API loses one that is
  under way, and the page says so.
- The key travels in a header: outside a trusted network put HTTPS before the
  API and set `Api:PublicUrl` of the UI to that address.
- Not part of this: the AI speaking up by itself, a shared memory, and agents in
  a run using MCP servers of others.

## Update 2027-01-01: the page opens beside the conversation

- The conversation stands left, the page is opened right of it, as with a document in a chat.
  "Hide" leaves the page alone, "Close page" leads to the start page, which is the conversation.
- Both fit from 1180 px on, in the workflow designer from 1500 px on. Up to 1800 px the menu gets
  narrow for it.
- Without room for both the conversation covers the page, only when asked and only on that page.

## Update 2027-01-01: who goes straight to a page sees the page alone (issue #68)

- From the menu or an address a page opens alone. What is opened from the conversation opens beside
  it, and a page that was loaded again stays as it was. Nothing is remembered beyond the tab.
- On the start page the conversation opens the first thing it shows (`show`) as a page beside itself,
  after an answer to something said in that window. Later it may put another page in its place, but only
  while nobody touched the one it brought, and never while a text is half written.
- A page can only be closed beside the conversation; otherwise nothing would be left.
- A page chosen in the menu fades in and does not move (issue #70). When a page is closed, the talk waits
  until the start page is there and turns into it on its way to the middle.
- Opening and closing glides, except for people who asked their system for less motion. The layout
  changes at once and both parts then move from where they stood, so a page is laid out once.

## Update 2027-01-02: everything can be set up by talking, and credentials stay out (issues #101, #102, #103)

- **All of the configuration** is in the list of tools, also deleting. A test compares the API with the list;
  what is missing stands there with its reason (signing in, access keys, the designer, approvals).
- The model gets these actions in two steps, `configuration_actions` for an area and then `configure`, so that
  forty descriptions do not fill every question, which smaller models in the house would feel.
- **A change names only what becomes different.** The system reads how it is, lays the change over it, and shows
  the person "old -> new". A change that changes nothing is not suggested.
- **Over MCP** there is no person who says yes to each step. So who may do what, where credentials go, which
  commands run on a stage, and everything that cannot be undone are not there.
- **Credentials:** a suggestion that needs one has a field for it. The value goes with the yes straight to the
  API and is part of no message, no prompt and no log. A stored token does not follow to another address: the
  person enters it again. Messages with something that looks like a credential are not sent, and the page
  offers the field instead; when the model asks for one, the field appears as well. This knows the usual forms
  of tokens and "password: ...", not every possible one.
- Beside a page the conversation names what it shows, as a link, instead of showing it a second time.
