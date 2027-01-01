namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the run graph component: mermaid rendering call, node cards
/// fallback and active-node highlighting.
/// </summary>
public sealed class RunGraphComponentTests
{
    [Fact]
    public void Render_CallsMermaidRenderWithGraphCode()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        var invocation = context.JSInterop
            .VerifyInvoke("agentFlow.renderGraph");
        invocation.Arguments.Count.ShouldBe(2);
        ((string)invocation.Arguments[0]).ShouldStartWith("graph-");
        ((string)invocation.Arguments[1]).ShouldBe(graph.Mermaid);
    }

    [Fact]
    public void Render_ShowsNodeCardsWithRolesAndStatuses()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph));

        cut.FindAll(".node-card").Count.ShouldBe(2);
        cut.Markup.ShouldContain("Architect");
        cut.Markup.ShouldContain("architect");
        cut.Markup.ShouldContain("Completed");
        cut.Markup.ShouldContain("state-completed");
    }

    [Fact]
    public void Render_MarksActiveNodeWithIsActiveClass()
    {
        var graph = CreateGraph();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = context.Render<RunGraph>(parameters => parameters
            .Add(p => p.Graph, graph)
            .Add(p => p.ActiveNodeId, "implementer"));

        cut.Markup.ShouldContain("is-active");
        cut.Find(".node-card.is-active").TextContent.ShouldContain("Implementer");
    }

    private static GraphDto CreateGraph() => new(
        WorkflowId: "sample-1",
        Title: "Architect -> Implementer",
        Description: "Test graph",
        TriggerKind: "OnTaskCreated",
        Nodes:
        [
            new GraphNodeDto("architect", "Architect", "architect", "architect", "stub", false, "Completed"),
            new GraphNodeDto("implementer", "Implementer", "implementer", "implementer", "stub", true, "Running"),
        ],
        Edges: [new GraphEdgeDto("architect", "implementer", null, false)],
        Mermaid: "flowchart TD\n    n_architect[Architect]");
}
