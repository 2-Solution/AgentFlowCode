namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Smoke tests for the workflow canvas: nodes render as cards, connecting
/// two nodes edits the shared structured spec, self-loops are rejected and
/// loop edges can be removed.
/// </summary>
public sealed class WorkflowCanvasComponentTests
{
    [Fact]
    public void Render_ShowsNodeCardsAndSequentialEdges()
    {
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, Spec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node").Count.ShouldBe(2);
        cut.FindAll(".canvas-edge").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Markup.ShouldContain("architect");
        cut.Markup.ShouldContain("implementer");
    }

    [Fact]
    public void Connect_BackEdgeWithoutQuestion_IsRejectedInTheUi()
    {
        var spec = Spec();
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        // "connect" from the second node back to the first without a question
        // is rejected; forward connection reorders instead. Use the second
        // node's port on the first node: back edge without question fails.
        cut.FindAll(".canvas-port")[1].Click();
        cut.FindAll(".canvas-node")[0].Click();

        cut.Markup.ShouldContain("question");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer"]);
    }

    [Fact]
    public void Connect_ForwardSkip_ReordersTargetBehindSource()
    {
        var spec = Spec();
        spec.Nodes = [.. spec.Nodes, new WorkflowNodeSpec("third", "third", "third", "implementer", "stub", null, null)];
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-port")[0].Click();
        cut.FindAll(".canvas-node")[2].Click();

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "third", "implementer"]);
        cut.Markup.ShouldContain("now follows");
    }

    [Fact]
    public void AddNode_AppendsNodeToTheSpec()
    {
        var spec = Spec();
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.Find(".canvas-toolbar button").Click();

        spec.Nodes.Count.ShouldBe(3);
        spec.Nodes[2].Id.ShouldBe("node-3");
    }

    [Fact]
    public void RemoveNode_RemovesCardAndSpecEntry()
    {
        var spec = Spec();
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node-remove")[0].Click();

        spec.Nodes.Select(n => n.Id).ShouldBe(["implementer"]);
        cut.FindAll(".canvas-node").Count.ShouldBe(1);
    }

    [Fact]
    public void ClearLoop_OnLoopEdgeClick_ClearsTheQuestionLoop()
    {
        var spec = Spec();
        spec.Nodes =
        [
            spec.Nodes[0],
            spec.Nodes[1] with
            {
                Question = new QuestionNodeSpec("ok?", ["retry", "done"], "done", "ask", "retry", "architect", 2),
            },
        ];
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, spec)
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.Find(".canvas-edge-loop").Click();

        spec.Nodes.Single(n => n.Id == "implementer").Question!.LoopTarget.ShouldBeNull();
        cut.FindAll(".canvas-edge-loop").Count.ShouldBe(0);
    }

    [Fact]
    public void Render_ParallelSpec_MarksForkNodeAndDrawsSplitAndRejoinEdges()
    {
        // ADR 0018: the canvas renders the parallel fork as a card (with the
        // branch count) plus one edge into each branch head and one edge
        // from each branch tail to the join successor.
        using var context = new BunitContext();
        var cut = context.Render<WorkflowCanvas>(parameters => parameters
            .Add(p => p.Spec, ParallelSpec())
            .Add(p => p.SpecChanged, () => { })
            .Add(p => p.SelectedNodeIdChanged, _ => { }));

        cut.FindAll(".canvas-node-fork").Count.ShouldBe(1);
        cut.Markup.ShouldContain("parallel fork - 2 branches");
        var fork = cut.FindAll(".canvas-node").Single(n => n.TextContent.Contains("Review fork"));
        fork.ClassList.ShouldContain("canvas-node-fork");
        // 1 edge into each of the 2 branch heads + 1 edge from each branch tail.
        cut.FindAll(".canvas-edge").Count.ShouldBe(4);
    }

    private static WorkflowSpec ParallelSpec() => new(
        "demo",
        "Demo",
        string.Empty,
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec(
                "review-fork", "Review fork", "parallel", "parallel", "stub", null, null)
            {
                Branches =
                [
                    [new WorkflowNodeSpec("code-review", "Code review", "code-review", "reviewer", "stub", null, null)],
                    [new WorkflowNodeSpec("security-review", "Security review", "security-review", "reviewer", "stub", null, null)],
                ],
            },
            new WorkflowNodeSpec("consolidate", "Consolidate", "consolidate", "consolidator", "stub", null, null),
        ]);

    private static WorkflowSpec Spec() => new(
        "demo",
        "Demo",
        string.Empty,
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec("architect", "Architect", "architect", "architect", "stub", null, null),
            new WorkflowNodeSpec("implementer", "Implementer", "implementer", "implementer", "stub", null, null),
        ]);
}
