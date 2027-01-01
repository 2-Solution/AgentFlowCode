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
    };
}
