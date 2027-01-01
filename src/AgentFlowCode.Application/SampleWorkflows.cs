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
    /// default_workflow.py), ported to the declarative format. The original
    /// fans Code Review and Security Review out in parallel and consolidates
    /// them; the current grammar (ADR 0002) is sequential with question
    /// loops, so both reviews run one after the other and each one loops
    /// its findings back to the Implementer itself — semantically the same
    /// fix loop, one fan-out branch per reviewer.
    /// </summary>
    public const string AgentFlowDefault = """
        kind: Workflow
        id: agentflow-default
        title: AgentFlow default workflow
        description: >
          Architect plans, the user approves the requirements, the
          Orchestrator splits the work, the Implementer builds, Code Review
          and Security Review inspect the checkpoint (findings loop back to
          the Implementer), the Architect verifies the result. Ported from
          AgentFlow's default_workflow.py; the parallel review fan-out is
          flattened to sequential reviews because the grammar is sequential
          (ADR 0002).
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
              prompt: Requirements, assumptions and the plan look good?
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
          - kind: InvokeAgent
            id: code-review
            title: Code Review
            agent:
              name: code-reviewer
              role: code-reviewer
              harness: stub
            question:
              prompt: Code findings found — send back to the Implementer?
              choices: [no-findings, fix]
              default: no-findings
              mode: ask
              loop:
                choice: fix
                target: implementer
                maxLoops: 3
          - kind: InvokeAgent
            id: security-review
            title: Security Review
            agent:
              name: security-reviewer
              role: security-reviewer
              harness: stub
            question:
              prompt: Security findings found — send back to the Implementer?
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
