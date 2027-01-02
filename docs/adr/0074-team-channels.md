# 0074 Team channels are connections

Status: accepted
Date: 2027-01-02
Extends: 0047, 0055, 0067 (issue #56)

## Context

The step "Notify people" knew only channels from the environment file of the server
(ADR 0047). Who wanted one more had to edit a file and restart, nobody was responsible
for it, and every project could use every channel.

## Decision

- **A channel is a connection** (ADR 0055) of the kind `Chat` (Slack, Mattermost, Google
  Chat: a webhook that takes `text`) or `Teams`. It has an owner, and it is for all
  projects or for some. A run of another project is told that the channel is not for it.
- **Its address is its credential.** Whoever knows it can post, so it is stored encrypted
  like a token, is shown in no list and stands in no log or error.
- A workflow still names the channel, never an address. A connection comes before a channel
  of the same name from the environment file; those go on working, also for e-mail.
- Only a message shows whether a channel works, so the state says just that, and its page
  sends one on request.
- **Channels only tell.** What people write in a channel is read through a tool server
  (ADR 0067): there the tools are accepted one by one, and what comes back is information.
  A second way for the same would need its own limits.

## Consequences

- Each message is a step of the run, with its outcome.
- E-mail is still set up on the server, because a mail server is no address of one channel.
