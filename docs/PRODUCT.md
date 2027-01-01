# What AgentFlowCode should become

The direction the product owner set in January 2027. What is not built yet has an
issue; the decisions for what is built are in `docs/adr/`.

## Who it is for

Software engineers and the teams around them. Technical terms are fine; clutter is not. The product is
for **coding**: resources, stages and models matter as far as a project needs them.

## Principles

1. **Talk first.** Everything can be said to the AI on any page, and the start page is
   that talk. The AI shows the part of the app it talks about instead of describing it.
2. **Same rights, same rules.** The AI, a program over MCP and a click use the same
   actions. A person says yes to every change; approvals and deleting stay with people.
3. **Relieve, do not overload.** Show what needs the person now. When the AI needs
   several answers, say how many are left ("1 of 3"), and only when it needs them, never
   to hand out information bit by bit.
4. **Not everything the AI knows is shown.** Its own context stays quiet but can be
   found. What the person needs as shared truth is visible and can be changed.
5. **The AI speaks up by itself, rarely.** When a workflow is risky or incomplete for a
   project, when something contradicts what is recorded, when something can be removed.
6. **Rules are sentences, not code.** What is helpful differs by person. The system
   collects facts ("not reachable for three weeks, was there daily before"), judges them
   by readable rules of that person, and learns from yes, no and "no, because". Absent
   for a day is not gone.
7. **One mould, different pictures.** Type, colours and buttons are shared, the main
   picture of a page is its own. The line drawing of the run page fits work that cannot
   be seen; it is not the style of every page (ADR 0051).
8. **Pictures before property lists,** detail on request, in the exact
   terms engineers use.
9. **Calm pages.** A page shows the state; what is not set up is offered under "Add", details
   and forms open at the side when asked for (ADR 0053).

## How work is done

- **Workflows are an example, not a fixed process.** Users build their own, for a ticket
  or a whole backlog, by hand or automatic as far as they allow.
- **The system does what follows rules:** git, pull requests, checks, deploys, order of
  stages. Models do what needs judgement. Instructions in a prompt are no protection, so
  each step gets only the tools its type needs (ADR 0035), at the backlog as well.
- **Hand-overs belong to the system** (ADR 0033). The ticket holds the order and the
  result for people; the run holds approved plan, answers, findings and hand-overs; git
  holds the code. Each specialist writes its short hand-over with its answer; there is no
  extra step that summarises, because summaries lose details. What has to stay exact is
  passed on unchanged. Agents do not gather their context from ticket comments:
  old and new mix there, and in public repositories anybody can write them.
- **Agents ask like a colleague:** only what is unclear, with options and a recommendation.
- **No lock-in:** several trackers, code hosts, CIs, agents and models, subscription or
  API key, local or hosted.

## Technology choices that came up

- **Blazor stays.** AgentFlow's look is the reference for the run page, not its Vue code.
  The run page is smooth with one diagram updated in place (ADR 0027, 0030).
- **Agents are connected directly, not over ACP**, until it is clear that nothing is lost
  (limits per step, locked settings, sign-in). ACP connects us with agents, MCP connects
  programs with tools; neither is a sandbox.
