# 0063 Stage types of all projects

Status: accepted
Date: 2027-01-01

## Context

Stages belong to a project (ADR 0043). Nothing told which stages of different projects belong
together, although applications that talk to each other do so on "their" test or production.

## Decision

- An administrator keeps one list of stage types for all projects: name, position on the way to
  production, and whether it is production. Development, Test and Production are there from the start.
- Each stage of a project has one type. Stages of the same type belong together.
- Whether a stage is production follows from its type. `ProjectStage.Kind` stays as a copy, because
  the rules of a stage (no load test, approval) ask for it.
- A stage without a type gets one by its name, but never one that changes whether it is production:
  rules must not become weaker on their own.
- **Stage types** in the settings shows a column for each type and a row for each project, with what
  runs there and whether it answers.

## Consequences

- Nothing has to be set up again after the update.
- A type that is in use cannot be deleted; making a type production counts for all its stages at once.
- A release does not check yet whether what the application depends on has passed the same type. For
  that, a project would have to say what it depends on.
