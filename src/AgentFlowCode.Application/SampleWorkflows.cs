namespace AgentFlowCode.Application;

/// <summary>
/// Sample declarative workflows shipped with the application; used as
/// creation templates in the UI and in tests.
/// </summary>
public static class SampleWorkflows
{
    /// <summary>architect -> implementer -> code-reviewer with a review loop (ask mode).</summary>
    public const string ArchitectImplementerReviewer = """
        kind: Workflow
        id: arch-impl-review
        title: Architect -> Implementer -> Reviewer
        description: >
          Three agent roles run sequentially; the code reviewer asks the user
          to approve or revise, and "revise" loops back to the implementer.
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
          - kind: InvokeAgent
            id: code-reviewer
            title: Code Reviewer
            agent:
              name: code-reviewer
              role: code-reviewer
              harness: stub
            question:
              prompt: Approve the implementation?
              choices: [approve, revise]
              default: approve
              mode: ask
              loop:
                choice: revise
                target: implementer
                maxLoops: 3
        """;

    /// <summary>Same flow, but the question is answered automatically (auto mode).</summary>
    public const string ArchitectImplementerReviewerAuto = """
        kind: Workflow
        id: arch-impl-review-auto
        title: Architect -> Implementer -> Reviewer (auto)
        description: >
          Same roles as the ask-mode sample, but the review question is
          answered automatically with the default choice.
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
          - kind: InvokeAgent
            id: code-reviewer
            title: Code Reviewer
            agent:
              name: code-reviewer
              role: code-reviewer
              harness: stub
            question:
              prompt: Approve the implementation?
              choices: [approve, revise]
              default: approve
              mode: auto
              loop:
                choice: revise
                target: implementer
                maxLoops: 3
        """;

    /// <summary>Same flow with a paused review question (pause mode).</summary>
    public const string ArchitectImplementerReviewerPause = """
        kind: Workflow
        id: arch-impl-review-pause
        title: Architect -> Implementer -> Reviewer (pause)
        description: >
          Same roles as the ask-mode sample, but the run is parked while the
          question is open.
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
          - kind: InvokeAgent
            id: code-reviewer
            title: Code Reviewer
            agent:
              name: code-reviewer
              role: code-reviewer
              harness: stub
            question:
              prompt: Approve the implementation?
              choices: [approve, revise]
              default: approve
              mode: pause
              loop:
                choice: revise
                target: implementer
                maxLoops: 3
        """;

    /// <summary>All built-in samples by name.</summary>
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Architect-Implementer-Reviewer (ask)"] = ArchitectImplementerReviewer,
        ["Architect-Implementer-Reviewer (auto)"] = ArchitectImplementerReviewerAuto,
        ["Architect-Implementer-Reviewer (pause)"] = ArchitectImplementerReviewerPause,
        ["AgentFlow default workflow"] = AgentFlowDefault,
    };

    /// <summary>
    /// The AgentFlow default workflow (backend/agentflow/workflow/
    /// default_workflow.py), ported to the declarative format
    /// (ADR 0002 + ADR 0017) with the question model of ADR 0024 and ADR
    /// 0026: the Architect's discovery question is a Claude-Code-style
    /// option question — the workflow prompt instructs the agent to propose
    /// 2-4 concrete resolution options with the recommended one marked, and
    /// a typed answer stays available as a fallback (`freeText: true`) —
    /// and a dedicated Requirements Approval node asks the user to approve
    /// the plan ("revise" loops back to the Architect), the Orchestrator
    /// splits the work, the Implementer builds, Code Review and Security
    /// Review inspect the checkpoint in parallel, the Consolidate step
    /// merges their findings ("fix" loops back to the Implementer, at most
    /// three times), the Architect verifies the result and the run ends
    /// Ready for PR.
    /// </summary>
    public const string AgentFlowDefault = """
        kind: Workflow
        id: agentflow-default
        title: AgentFlow default workflow
        description: >
          The Architect raises its open points as option questions with a
          stated recommendation (the typed answer stays as a fallback), the
          Requirements Approval node asks the user to approve the plan
          ("revise" loops back to the Architect), the Orchestrator splits
          the work, the Implementer builds, Code Review and Security Review
          inspect the checkpoint in parallel, the Consolidate step merges
          their findings ("fix" loops back to the Implementer, at most three
          times), the Architect verifies the result and the run ends Ready
          for PR. Port of
          AgentFlow's default_workflow.py with a parallel review fork
          (ADR 0002, ADR 0017), free-text questions (ADR 0024) and option
          questions with a recommendation (ADR 0027).
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
            question:
              prompt: >
                The requirement is ambiguous. Read it, then propose 2-4 concrete
                ways to resolve the ambiguity (each one a short, specific
                option such as "keep billing reversible with a soft delete"),
                mark the option you recommend and say why, and ask the user to
                decide. List the options exactly as your answer; the first
                option is marked as recommended, so lead with your
                recommendation. The user may answer with any option or type
                their own.
              choices: [recommendation, type-your-own]
              recommended: recommendation
              freeText: true
              mode: ask
          - kind: InvokeAgent
            id: requirements-approval
            title: Requirements Approval
            agent:
              name: approval
              role: architect
              harness: stub
            question:
              prompt: The plan is ready for review. Approve the requirements, assumptions and the plan?
              choices: [approve, revise]
              default: approve
              mode: ask
              loop:
                choice: revise
                target: architect
                maxLoops: 2
          - kind: InvokeAgent
            id: orchestrator
            title: Orchestrator
            agent:
              name: orchestrator
              role: orchestrator
              harness: stub
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
          - kind: Parallel
            id: review-fork
            title: Review Fork
            branches:
              - - kind: InvokeAgent
                  id: code-review
                  title: Code Review
                  agent:
                    name: code-reviewer
                    role: code-reviewer
                    harness: stub
              - - kind: InvokeAgent
                  id: security-review
                  title: Security Review
                  agent:
                    name: security-reviewer
                    role: security-reviewer
                    harness: stub
          - kind: InvokeAgent
            id: consolidate
            title: Consolidate Findings
            agent:
              name: consolidate
              role: consolidate
              harness: stub
            question:
              prompt: Changes needed?
              choices: [no-findings, fix]
              default: no-findings
              mode: ask
              loop:
                choice: fix
                target: implementer
                maxLoops: 3
          - kind: InvokeAgent
            id: final-architect
            title: Final Architect Verification
            agent:
              name: architect
              role: architect
              harness: stub
          - kind: InvokeAgent
            id: ready-for-pr
            title: Ready for PR
            agent:
              name: terminal
              role: terminal
              harness: stub
        """;
}
