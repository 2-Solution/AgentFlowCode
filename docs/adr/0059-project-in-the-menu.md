# 0059 - The menu keeps a project, and work stands apart from configuration

Status: accepted, 2027-01-01. Issue #60.

## Context

The menu mixed what people work with (tasks) and what they set up (workflows, resources, AI). Everything
about a project stood on one long page: repositories, backlogs, items, stages, rules.

## Decision

- The menu holds one chosen project. It comes from the address; on pages without one it is the last one,
  kept in a cookie. Switching the project stays on the same kind of page.
- Work: overview, backlog, repositories, runs; each has an address below `/projects/{id}`.
- Configuration is one entry, at the very bottom, with a gear (issue #97). All projects are listed and edited there as well (issue #98). Its menu takes the place of the normal one, with a way back at
  the top (issue #71): project settings, stages, workflows, resources, AI. A settings page opened by its
  address shows that menu, too. Stages are there because they are set up once.
- Runs of all projects stay at `/tasks`; a single run keeps its address.
- The menu stays rendered statically (issue #32). It asks the API for the projects on each page; without
  an answer the rest of the menu stays.
- The pages of a project share `ProjectPage` (loading, errors) and `ProjectFrame` (head), nothing more.

## Consequences

- Rules for which workflow a ticket gets are settings; the backlog page only links to them.
- A page reads only what it shows, so a tracker that is away no longer slows the repositories.

## Update: the project is chosen in the header (issue #109)

The header of every page starts with the project, and only there it is
changed. The menu shows the pages of that project without offering the
choice. Changing it keeps the kind of page; who sets something up stays in
the configuration. `ProjectMenu` loads the projects and hands the choice to
the header as a section ("project").

## Update: the choice stands in the sub header (issue #130)

It stands first below the title, and only on pages that another project shows
too: the pages of a project and its settings (`ProjectChoice`, by way of
`PageHead`). Pages of all projects, of one ticket or one run, of the account and
of the users offer none, since there it would change nothing. The menu goes on
with the project worked on last.
