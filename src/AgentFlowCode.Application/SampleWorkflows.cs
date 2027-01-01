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
        ["Plan backlog"] = PlanBacklog,
        ["Ticket to pull request"] = TicketToPullRequest,
    };

    /// <summary>
    /// The reviewers judge the pull request, and what is merged is what they saw (ADR 0058).
    /// </summary>
    public const string TicketToPullRequest = """
        kind: Workflow
        id: ticket-to-pull-request
        title: Ticket to pull request
        description: >
          The Implementer works on a branch of its own. The system pushes it and
          opens the pull request; the reviewers judge exactly that difference.
          Blocking findings and failed checks go back to the Implementer. A
          person approves, then the system merges. Without checks at the code
          host, add a step "checks" with the commands of the project.
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: claude
          - kind: System
            id: open-pull-request
            title: Open pull request
            run: openPullRequest
          - kind: System
            id: await-checks
            title: Wait for checks
            run: awaitChecks
            onFailure: implementer
            maxLoops: 3
          - kind: Parallel
            id: reviews
            title: Reviews
            branches:
              - - kind: InvokeAgent
                  id: code-review
                  title: Code review
                  agent:
                    name: code-reviewer
                    role: code-reviewer
                    harness: claude
              - - kind: InvokeAgent
                  id: security-review
                  title: Security review
                  agent:
                    name: security-reviewer
                    role: security-reviewer
                    harness: claude
          - kind: InvokeAgent
            id: consolidate
            title: Consolidate findings
            agent:
              name: consolidate
              role: consolidate
              harness: stub
            question:
              prompt: Fix them in another round or accept the result as it is?
              choices: [fix, accept]
              default: accept
              byFindings: true
              mode: ask
              loop:
                choice: fix
                target: implementer
                maxLoops: 4
          - kind: InvokeAgent
            id: approval
            title: Approve merge
            agent:
              name: approval
              role: approval
              harness: stub
            question:
              prompt: Merge the pull request, or say what should change?
              choices: [approve, revise]
              default: approve
              mode: ask
              loop:
                choice: revise
                target: implementer
                maxLoops: 3
                feedback: true
          - kind: System
            id: merge
            title: Merge
            run: mergePullRequest
        """;

    /// <summary>Triage of a backlog, approval of the plan, then wave by wave (ADR 0046).</summary>
    public const string PlanBacklog = """
        kind: Workflow
        id: plan-backlog
        title: Plan backlog
        trigger:
          kind: OnBacklog
        actions:
          - kind: InvokeAgent
            id: triage
            title: Triage
            agent:
              name: triage
              role: triage
              harness: stub
          - kind: InvokeAgent
            id: approval
            title: Approve plan
            agent:
              name: approval
              role: approval
              harness: stub
            question:
              prompt: Work off the backlog like this?
              choices: [approve, revise]
              default: approve
              mode: ask
              loopOn: revise
              loopTarget: triage
              maxLoops: 3
          - kind: System
            id: apply-plan
            title: Apply plan
            run: applyPlan
          - kind: System
            id: waves
            title: Work off waves
            run: startWaves
            limit: 2
        """;

    /// <summary>
    /// AgentFlow's fixed workflow (<c>default_workflow.py</c>), steps and
    /// decisions alike (ADR 0031): the Architect asks only what is unclear,
    /// a person approves the plan, the review findings decide by themselves
    /// whether the Implementer fixes, and a person confirms Ready for PR.
    /// </summary>
    public const string AgentFlowDefault = """
        kind: Workflow
        id: agentflow-default
        title: AgentFlow default workflow
        description: >
          The Architect works out the requirements and asks the user option
          questions only where they are unclear. A person approves the plan or
          sends it back with feedback. The Orchestrator splits the work, the
          Implementer builds, Code Review and Security Review inspect the
          result in parallel. Consolidate Findings goes on by itself or sends
          blocking findings back to the Implementer; after five review rounds a
          person decides. The Architect verifies the result and a person
          confirms Ready for PR. Port of AgentFlow's default_workflow.py
          (ADR 0031).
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
              prompt: The Architect has an open question; see its output. What should it know?
              agentChoices: true
              freeText: true
              mode: ask
          - kind: InvokeAgent
            id: requirements-approval
            title: Requirements Approval
            agent:
              name: approval
              role: approval
              harness: stub
            question:
              prompt: Approve the requirements, assumptions and the plan, or say what should change?
              choices: [approve, revise]
              default: approve
              mode: ask
              loop:
                choice: revise
                target: architect
                maxLoops: 3
                feedback: true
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
              prompt: Fix them in another round or accept the result as it is?
              choices: [fix, accept]
              default: accept
              byFindings: true
              mode: ask
              loop:
                choice: fix
                target: implementer
                maxLoops: 4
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
            question:
              prompt: Confirm the assessment to mark the work Ready for PR.
              choices: [approve]
              default: approve
              mode: ask
        """;
}
