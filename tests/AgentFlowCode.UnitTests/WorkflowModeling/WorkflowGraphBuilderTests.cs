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

    private WorkflowGraph GraphOf(string yaml) =>
        WorkflowGraphBuilder.Build(this.parser.Parse(yaml));
}
