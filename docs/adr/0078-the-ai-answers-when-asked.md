# 0078 - The AI answers when it is asked and keeps nothing about people

- Status: accepted
- Date: 2027-01-02
- Supersedes: 0069 (issue #126)

## Context

By ADR 0069 the AI spoke up by itself, by rules each person could change, and kept facts about people and, before,
about projects. It needed pages, rules and a judgement of its own, and asked the inference server questions nobody
typed. What does not go on without a person meanwhile has a page of its own, "Needs you" (issue #122), made by the
system without an AI.

## Decision

- The hints, the rules for them and "Help from the AI" are gone, with their API and the setting `Hints:Minutes`.
- The AI keeps no facts about people or projects. Their tables are removed with what they hold.
- The assistant stays as in ADR 0052: it answers, looks things up and suggests changes a person agrees to. The
  conversation itself is kept as before, until the person clears it.
- Devices, and since when something does not answer, stay (ADR 0070). "Needs you" shows it.

## Consequences

- The inference server is only asked when a person writes or a run needs it.
- What the agents should know about a project belongs into its repository.
- Nobody is warned of a workflow that merges or deploys without a test. The assistant says it when it is asked about
  the workflow.
