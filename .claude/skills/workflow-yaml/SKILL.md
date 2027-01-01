---
name: workflow-yaml
description: Author or extend AgentFlowCode workflow YAML definitions (kind: Workflow with InvokeAgent actions, questions, loops and Parallel fork/join blocks). Use when writing a workflow file, a sample, or parser support for new syntax.
---

# Workflow YAML

The format (ADR 0002) is the MAF declarative dialect restricted to what
AgentFlowCode supports:

```yaml
kind: Workflow          # required, exactly "Workflow"
id: unique-id           # required, unique in the file
title: Human title      # required
description: >          # optional
trigger:
  kind: OnTaskCreated   # the only trigger today
actions:                # at least one; executed in declaration order
  - kind: InvokeAgent   # the only action kind today
    id: node-id         # required, unique, [a-z-]
    title: Human title
    agent:
      name: agent-name  # required
      role: architect | implementer | code-reviewer | security-reviewer
      harness: stub     # the executor adapter (ADR 0008)
    question:           # optional; asks the user after this node ran
      prompt: Approve the implementation?
      choices: [approve, revise]
      default: approve          # must be in choices
      mode: ask                 # auto | ask | pause (ADR 0007)
      loop:                     # optional; loops back on one choice
        choice: revise          # must be in choices
        target: implementer     # an earlier action, or the action itself
        maxLoops: 3             # >= 1; reached -> auto-answer with default
      recommended: approve      # optional; choice the agent recommends (must be in choices)
      freeText: true            # optional; a typed answer is accepted besides the choices
      # Without choices the question is free text (ADR 0024): omit
      # choices, default, loop and mode auto; mode must be ask or pause.
      agentChoices: true        # optional; the agent proposes 2-4 options and recommends one;
                                # declared choices are the fallback; not with loop
      # recommended needs choices, freeText needs choices or agentChoices (ADR 0029).
  - kind: Parallel       # ADR 0017: runs the branches concurrently
    id: review-fork      # required, unique
    title: Reviews       # required
    branches:            # at least 2 branches, each non-empty; the same
      - - kind: InvokeAgent   # agent actions as above
          id: code-review
          agent: { name: code-review, role: code-reviewer, harness: stub }
      - - kind: InvokeAgent
          id: security-review
          agent: { name: security-reviewer, role: security-reviewer, harness: stub }
```

Validation rules (enforced by `WorkflowYamlParser`, all errors are
collected, not first-fail): kind must be Workflow, at least one action,
only `InvokeAgent` and `Parallel` actions, unique action ids (branch
members share the global id space), agent name/role/harness required,
mode in auto/ask/pause, default in choices, loop.target must reference
an earlier action or the action itself, maxLoops >= 1, a question without
choices is free text (ADR 0024) and rejects default, loop, recommended,
freeText and mode auto, recommended must be in choices (ADR 0029),
Parallel needs
>= 2 non-empty branches, loops inside a branch must stay within the
branch and not cross the fork boundary, branch members are not
addressable from outside their branch.

When adding NEW syntax: extend the DTO classes and validation in
`src/AgentFlowCode.Application/WorkflowModeling/`, map it in
`WorkflowGraphBuilder` (so the UI renders it), extend `MafWorkflowFactory`
if it changes execution, add a sample or extend the samples, and add parser
tests to `WorkflowYamlParserTests.cs`. Update ADR 0002's format section.

Ready samples: `samples/architect-implementer-reviewer.yaml`,
`samples/agentflow-default.yaml` (the faithful AgentFlow default
workflow with the parallel review fork, ADR 0017) and the constants in
`src/AgentFlowCode.Application/SampleWorkflows.cs` (ask, auto and pause
variants).
