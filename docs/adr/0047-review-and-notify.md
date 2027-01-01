# ADR 0047: People in the flow: reviews of a pull request, and notifications

Status: accepted (issue #39)

**`run: awaitReview`** waits until a person reviews the pull request at the code host.

- An approval leads on, a request for changes goes to `onFailure` with the comments,
  a merge by a person counts as merged, a closed pull request ends the run.
- Only people with write access count. In a public repository anyone can comment, and
  a comment becomes an instruction for an agent. GitHub is asked for the permission;
  at GitLab only reviewers, at Azure DevOps only voters of the pull request count.
- Only the word about the current commit counts. GitHub names the commit of a review.
  GitLab and Azure DevOps keep an approval when a new commit arrives, so there it must
  be younger than the commit.
- A comment goes back once; the journal remembers it, also over a restart. After the
  next push the step waits for a new word.
- It asks once a minute and gives up after 14 days.

**`run: notify`** sends `message` over `channel`. The workflow names a channel, never an
address, so neither a workflow nor an agent can send data to a place of its choice. The
text is the one of the workflow, with the title of the task and links; nothing an agent
wrote. A message that does not arrive is shown in the run and does not stop it.

Channels stand in `notifications.env` next to `compose.yaml`:

```
Notifications__PublicUrl=http://workstation:5152
# A chat: Slack, Mattermost, Google Chat; Format=teams for Microsoft Teams
Notifications__Channels__team__UrlEnvVar=TEAM_WEBHOOK
TEAM_WEBHOOK=https://...
# E-mail
Notifications__Channels__mail__SmtpHost=smtp.example.org
Notifications__Channels__mail__From=flow@example.org
Notifications__Channels__mail__To=me@example.org
```
