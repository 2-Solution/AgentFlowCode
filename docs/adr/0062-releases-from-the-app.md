# 0062 Releases are runs, also when a person starts them

Status: accepted
Date: 2027-01-01

## Context

ADR 0043 lets a workflow deploy to the stages of a project. A person could not: they saw the
stages only where these are set up, and a release needed a ticket with a workflow around it.

## Decision

- **Configuration > Stages** says what a stage is and how it is reached. **Stages** in the menu of the
  project shows what runs there, what comes next and what was there before.
- A release that a person starts is a run like all other work, with a workflow of its own per stage
  ("Release to ..."): approval if the stage asks for it, deployment, check, way back. So there is one
  place where the rules hold (`StageRules`), one place to answer, and one history.
- The system writes that workflow at the first release and keeps it to the rules of the stage as long
  as nobody changed it. A changed one belongs to the project and stays.
- What is released is a branch, or a commit that is in a branch of the repository: the one that runs on
  the stage before, or one from an earlier release. Nothing is built anew for the next stage.
- One release per stage at a time. What the rules forbid for certain is refused before the run starts.
- A workflow releases with the step "Release to a stage" (`run: deploy`), as before.

## Consequences

- The steps of a release are as visible and as changeable as those of any work.
- A run works in the first repository of a project, so a release does, too.
- Stages that something else deploys to are only watched.
