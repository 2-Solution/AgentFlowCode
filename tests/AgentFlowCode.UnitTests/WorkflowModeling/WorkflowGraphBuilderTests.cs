namespace AgentFlowCode.UnitTests.WorkflowModeling;

using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the renderable graph model and the Mermaid export.
/// </summary>
public sealed class WorkflowGraphBuilderTests
{
    private readonly WorkflowYamlParser parser = new();

    [Fact]
    public void Build_WithSequentialActions_CreatesSequentialEdges()
    {
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        graph.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer"]);
        graph.Edges.ShouldContain(e => e.From == "architect" && e.To == "implementer" && !e.IsLoop);
        graph.Edges.ShouldContain(e => e.From == "implementer" && e.To == "code-reviewer" && !e.IsLoop);
    }

    [Fact]
    public void Build_WithQuestion_ExposesQuestionAndLoopEdge()
    {
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        var question = graph.FindQuestion("code-reviewer").ShouldNotBeNull();
        question.Mode.ShouldBe(Domain.QuestionMode.Ask);
        question.LoopTarget.ShouldBe("implementer");

        graph.Edges.ShouldContain(e => e.IsLoop && e.From == "code-reviewer" && e.To == "implementer" && e.Label == "revise");
        graph.FindNode("code-reviewer").ShouldNotBeNull().HasQuestion.ShouldBeTrue();
    }

    [Fact]
    public void Export_ContainsNodesEdgesAndLoopLabel()
    {
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        var mermaid = MermaidExporter.Export(graph);

        mermaid.ShouldStartWith("flowchart TD");
        mermaid.ShouldContain("n_architect[");
        mermaid.ShouldContain("n_architect --> n_implementer");
        mermaid.ShouldContain("n_code_reviewer -. |revise| .-> n_implementer");
    }

    [Fact]
    public void Export_WithNodeStates_AppliesStatusClasses()
    {
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);
        var states = new Dictionary<string, Domain.NodeRunState>
        {
            ["architect"] = Domain.NodeRunState.Completed,
            ["implementer"] = Domain.NodeRunState.Running,
            ["code-reviewer"] = Domain.NodeRunState.Pending,
        };

        var mermaid = MermaidExporter.Export(graph, states, activeNodeId: "implementer");

        mermaid.ShouldContain("n_architect:::completed");
        mermaid.ShouldContain("n_implementer:::active");
        mermaid.ShouldContain("n_code_reviewer:::pending");
    }

    [Fact]
    public void Build_WithSequentialActionsOnly_ProducesTheSameGraphAsBefore()
    {
        // Backward compatibility (ADR 0018): a workflow without a parallel
        // block must keep the plain order-derived graph.
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        graph.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer"]);
        graph.Edges.Where(e => !e.IsLoop).Select(e => (e.From, e.To)).ShouldBe(
            [("architect", "implementer"), ("implementer", "code-reviewer")]);
    }

    [Fact]
    public void Build_WithParallelBlock_CreatesForkFanOutAndFanInEdges()
    {
        var graph = this.GraphOf(ParallelReviewYaml);

        graph.Nodes.Select(n => n.Id).ShouldBe(
            ["implementer", "review-fork", "code-review", "security-review", "consolidate"]);

        var fork = graph.FindNode("review-fork").ShouldNotBeNull();
        fork.IsParallel.ShouldBeTrue();
        fork.Role.ShouldBe("parallel");

        // Fan-out: the fork reaches every branch head; the fan-in: every
        // branch tail rejoins into the next action. No direct edge from the
        // predecessor past the fork, none from the fork past the branches.
        var plain = graph.Edges.Where(e => !e.IsLoop).Select(e => (e.From, e.To));
        plain.ShouldBe([
            ("implementer", "review-fork"),
            ("review-fork", "code-review"),
            ("review-fork", "security-review"),
            ("code-review", "consolidate"),
            ("security-review", "consolidate"),
        ]);
    }

    [Fact]
    public void Build_AgentFlowDefaultSample_HasForkAndConsolidateLoop()
    {
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.AgentFlowDefault);

        graph.Nodes.Count.ShouldBe(10);
        graph.FindNode("review-fork").ShouldNotBeNull().IsParallel.ShouldBeTrue();
        graph.Edges.ShouldContain(e => !e.IsLoop && e.From == "review-fork" && e.To == "code-review");
        graph.Edges.ShouldContain(e => !e.IsLoop && e.From == "review-fork" && e.To == "security-review");
        graph.Edges.ShouldContain(e => !e.IsLoop && e.From == "code-review" && e.To == "consolidate");
        graph.Edges.ShouldContain(e => !e.IsLoop && e.From == "security-review" && e.To == "consolidate");
        graph.Edges.ShouldContain(e => e.IsLoop && e.From == "consolidate" && e.To == "implementer" && e.Label == "fix");
        graph.Edges.ShouldContain(e => e.IsLoop && e.From == "requirements-approval" && e.To == "architect");
        graph.Edges.ShouldNotContain(e => !e.IsLoop && e.From == "implementer" && e.To == "consolidate");
    }

    [Fact]
    public void Build_WithFreeTextQuestion_MarksTheNodeAndQuestion()
    {
        // ADR 0024: a question without choices is a free-text question; the
        // graph exposes it so the UI renders an input field instead of
        // choice buttons. The AgentFlow default workflow no longer uses this
        // shape (ADR 0029), so it is checked on its own definition.
        var graph = this.GraphOf(FreeTextSample);

        var architect = graph.FindNode("architect").ShouldNotBeNull();
        architect.HasQuestion.ShouldBeTrue();
        architect.IsFreeTextQuestion.ShouldBeTrue();
        architect.AllowsFreeText.ShouldBeFalse();

        var question = graph.FindQuestion("architect").ShouldNotBeNull();
        question.IsFreeText.ShouldBeTrue();
        question.AcceptsFreeText.ShouldBeTrue();
        question.Choices.ShouldBeEmpty();
    }

    [Fact]
    public void Build_WithRecommendedChoiceAndFreeTextFallback_MapsThemOntoGraphAndNode()
    {
        // ADR 0029: the recommended choice rides on the graph question, the
        // free-text fallback on the node (the run view asks the user).
        var graph = this.GraphOf(OptionSample);

        var question = graph.FindQuestion("architect").ShouldNotBeNull();
        question.RecommendedChoice.ShouldBe("keep-legacy");
        question.AllowFreeText.ShouldBeTrue();
        question.AcceptsFreeText.ShouldBeTrue();

        var node = graph.FindNode("architect").ShouldNotBeNull();
        node.IsFreeTextQuestion.ShouldBeFalse();
        node.AllowsFreeText.ShouldBeTrue();
    }

    [Fact]
    public void Build_ChoiceQuestionWithoutRecommendation_HasNoMarker()
    {
        var graph = this.GraphOf(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        var question = graph.FindQuestion("code-reviewer").ShouldNotBeNull();
        question.RecommendedChoice.ShouldBeNull();
        question.AcceptsFreeText.ShouldBeFalse();
        graph.FindNode("code-reviewer").ShouldNotBeNull().AllowsFreeText.ShouldBeFalse();
    }

    [Fact]
    public void Export_WithRecommendedChoiceQuestionNode_MarksTheQuestionMarker()
    {
        // ADR 0024/0029: the marker says "(?)" for a choice question; only
        // a question without choices is marked "(?✎)".
        var graph = this.GraphOf(OptionSample);

        var mermaid = MermaidExporter.Export(graph);

        mermaid.ShouldContain("n_architect[\"Architect (?)\"]");
    }

    [Fact]
    public void Export_WithFreeTextQuestionNode_MarksTheQuestionMarker()
    {
        // ADR 0024: a free-text question node is marked "(?✎)" in the graph.
        var graph = this.GraphOf(FreeTextSample);

        var mermaid = MermaidExporter.Export(graph);

        mermaid.ShouldContain("n_architect[\"Architect (?✎)\"]");
    }

    /// <summary>Free-text question without choices (ADR 0024 shape).</summary>
    private const string FreeTextSample = """
        kind: Workflow
        id: understanding
        title: Understanding first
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
              prompt: What is your understanding of the requirements?
              mode: ask
        """;

    /// <summary>Option question with a recommendation and free-text fallback (ADR 0029).</summary>
    private const string OptionSample = """
        kind: Workflow
        id: options
        title: Options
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
              prompt: Which resolution?
              choices: [new-model, keep-legacy]
              recommended: keep-legacy
              freeText: true
              mode: ask
        """;

    [Fact]
    public void Build_ParallelAsLastAction_FansOutWithoutFanInEdges()
    {
        var yaml = """
            kind: Workflow
            id: fork-last
            title: Fork last
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: implementer
                title: Implementer
                agent:
                  name: implementer
                  role: implementer
                  harness: stub
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: a
                      title: A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                  - - kind: InvokeAgent
                      id: b
                      title: B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: stub
            """;

        var graph = this.GraphOf(yaml);

        var plain = graph.Edges.Where(e => !e.IsLoop).Select(e => (e.From, e.To));
        plain.ShouldBe([("implementer", "fork"), ("fork", "a"), ("fork", "b")]);
    }

    private WorkflowGraph GraphOf(string yaml) =>
        WorkflowGraphBuilder.Build(this.parser.Parse(yaml));

    private const string ParallelReviewYaml = """
        kind: Workflow
        id: parallel-review
        title: Parallel review
        trigger:
          kind: OnTaskCreated
        actions:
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
            title: Consolidate
            agent:
              name: consolidate
              role: consolidate
              harness: stub
        """;
}
