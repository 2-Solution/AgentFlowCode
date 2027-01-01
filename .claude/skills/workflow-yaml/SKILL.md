---
name: workflow-yaml
description: Author or extend AgentFlowCode workflow YAML definitions (kind: Workflow with InvokeAgent actions, questions and loops). Use when writing a workflow file, a sample, or parser support for new syntax.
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
        target: implementer     # must reference an EARLIER action
        maxLoops: 3             # >= 1; reached -> auto-answer with default
```

Validation rules (enforced by `WorkflowYamlParser`, all errors are
collected, not first-fail): kind must be Workflow, at least one action,
only `InvokeAgent` actions, unique action ids, agent name/role/harness
required, mode in auto/ask/pause, default in choices, loop.target must
reference an earlier action, maxLoops >= 1.

When adding NEW syntax: extend the DTO classes and validation in
`src/AgentFlowCode.Application/WorkflowModeling/`, map it in
`WorkflowGraphBuilder` (so the UI renders it), extend `MafWorkflowFactory`
if it changes execution, add a sample or extend the samples, and add parser
tests to `WorkflowYamlParserTests.cs`. Update ADR 0002's format section.

Ready samples: `samples/architect-implementer-reviewer.yaml` and the
constants in `src/AgentFlowCode.Application/SampleWorkflows.cs` (ask, auto
and pause variants).
