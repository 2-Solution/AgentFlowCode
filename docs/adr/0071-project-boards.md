# 0071 - A project board of GitHub is a backlog

- Status: accepted
- Date: 2027-01-02

## Context

A GitHub backlog was one repository (ADR 0016). Teams plan on a project board instead, with issues of several
repositories and a field "Status" that says how far each one is (issue #64).

## Decision

- No new kind of backlog. The **key** says what it is: `owner/repository`, or the board as in its address,
  `orgs/acme/projects/4` or `users/ada/projects/4`. A pasted address works too.
- A ticket of a board is named `owner/repository#12`, because numbers repeat between repositories. "#12" in its
  text means its own repository.
- Its **open issues** are the tickets. Drafts have no number and no comments, and pull requests are no tickets.
- The **state** comes from the field Status and goes back there. GitHub does not say which status ends a ticket, so the
  names tell (Done, Closed, ...). A status that means the same already stays: "In review" is not moved back
  to "In progress". Without a fitting status the label `in-progress` is used, as in a repository.
- The issue itself is opened and closed as well.
- The boards of an account are listed with its repositories. When some cannot be listed, the needed right is named.

## Consequences

- A board is read over GraphQL, all else over REST.
- A classic token needs the scope `project`. A fine-grained one needs the organization permission Projects;
  boards of a person may not be open to it.
- The order on the board is not changed.
- Another name for the field Status is not supported yet.
