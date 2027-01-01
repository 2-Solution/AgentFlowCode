# 0057 - More trackers and code hosts, and an inbox for all others

- Status: accepted
- Date: 2027-01-01

## Context

GitHub, GitLab, Azure DevOps and Jira were connected (ADR 0035, 0045). Teams with Jira often
keep their code at Bitbucket, others work with Linear or run their own servers.

## Decision

| System | Tickets | Code and pull requests | Pipelines |
|---|---|---|---|
| Bitbucket Cloud | - | yes | yes |
| Bitbucket Data Center | - | yes | it has none |
| Gitea, Forgejo | yes | yes | yes |
| Linear, YouTrack, OpenProject, Redmine, ServiceNow | yes | - | - |
| any other | sends them to the inbox | - | - |

- Bitbucket Cloud removed its issue tracker in August 2026, so there is no backlog for it.
- **Inbox.** A system without a connector posts a ticket to
  `/api/projects/{id}/backlogs/{id}/inbox` with the token of its connection. What is
  missing in the body stays as it was. Changes go back to the address of the connection, if it has one,
  as `{"backlogId", "event": "state|comment|labels|order", "id", ...}` with the same token.
- **Statuses with free names** (YouTrack, OpenProject, Redmine): "in progress" is the first
  open status whose name says so, else the second open one; everything after it counts as
  begun. Finished is what the tracker calls closed.
- OpenProject, Redmine and ServiceNow have no free labels. Waves and workers of a plan stay here.
- A list is complete only when it holds as many tickets as the tracker counts. Otherwise
  tickets the token may not see would be closed here.
- An own server is known from its connection, with path and port; no configuration file is
  needed. Without encryption only if the connection says `http://`.
- The client of the trackers follows no redirect: it would carry a key in a header of its
  own to another address.

## Not chosen

Trello, Asana, monday, ClickUp and Notion: every team builds its board differently there, so
nothing can be read for sure. They reach the inbox with their own automations.

## Consequences

`tools/test-trackers.sh` tests against real Gitea, Forgejo, Redmine and OpenProject servers,
and a YouTrack set up by hand. Bitbucket, Linear and ServiceNow are checked only against
recorded shapes of their documentation until somebody gives a trial account.

- Bitbucket Cloud takes no commit when merging, so it is compared right before.
- Only who was asked to review counts at Bitbucket Cloud.
- At ServiceNow an incident is resolved with the code "Solution provided"; the states of
  problems and change requests are left alone.
- Redmine ignores a status its workflow forbids without an error; it is read again and said.
