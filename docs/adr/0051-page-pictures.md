# 0051 - One picture per page: the start as a talk, the resources as things

- Status: accepted
- Date: 2027-01-01

## Context

Only the run page showed what it is about; the other pages were tables. People
without an IT background could not picture what a project runs on. Drawing every
page like the run page would make the pages hard to tell apart.

## Decision

- **Shared by all pages:** type, colours, spacing, buttons, menu and the meaning
  of the state colours. **Own to each page:** its main picture. The run page
  draws lines because the work of agents cannot be seen; resources can, so they
  are drawn as things that stand in a place.
- **Start (`/`)** reads like a talk instead of a dashboard: first what waits for
  the person, then what runs, then what ended. Open questions are answered right
  there, one after the other with "1 of 3", oldest first. A wish typed below
  becomes a ticket in the local backlog of the project and starts the workflow
  that is wired there (ADR 0013). When none fits, the ticket is taken back. The
  task list moved to `/tasks`.
- **Resources (`/resources`)** are read from what is set up already: the server,
  inference systems, stages (ADR 0043), signed-in coding agents and code hosts.
  Nothing is stored twice, so there is no table and no migration.
  `Surroundings` holds the rules. Names without a dot, `.local` and the like and
  private addresses count as "in your network".
- The page names a state only when something was asked: stages and repositories
  are, inference systems are not and say "Set up".

## Consequences

- Devices nobody set up do not appear, except the one the page is open on, which
  its browser names. Recording devices by hand, connecting them and choosing one
  for a stage need a store of their own; so does talking to an AI. Both are
  planned and not part of this decision.
- Further pages get their own picture step by step; until then they stay as
  they are.

## Addition (2027-01-02, issue #122): one dashboard, and a page for what needs a person

- **Needs you (`/needs-you`)** holds everything that does not go on without a person, of all projects: open
  questions, answered right there, what does not answer, and runs that failed lately. The header shows on every
  page that there is something, and how much; with nothing to do it shows nothing.
- So the start page, the dashboard and the list of runs no longer repeat it.
- **There is one dashboard.** It stands at the project chosen in the header (`/projects/{id}`): that one first and
  with more of it, then what runs, the runners and the other projects. `/dashboard` leads there.
- The sign asks every five seconds in every open window. Therefore `GET api/needs-you` answers only from what is
  kept here; whether a stage or a connection answers is known from the look of ADR 0070.

## Addition (2027-01-02, issue #128): TODOs are a list, and their pages open beside it

- "Needs you" is called **TODOs** (`/todos`) and is nothing but the list: what waits, what does not answer, what
  failed. It is decided on the page that holds it, so there is one place for each decision.
- **The side beside a page holds the assistant or the TODOs**, and the person switches. Each has a page of its own
  that is the same thing in full (`/` and `/todos`): an entry opens its page and the list moves to the left; when
  the page is closed, the list is the page again.
- Without room for both the page stands alone, as with the assistant.
