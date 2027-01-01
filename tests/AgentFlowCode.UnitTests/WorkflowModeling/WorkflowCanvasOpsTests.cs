namespace AgentFlowCode.UnitTests.WorkflowModeling;

using AgentFlowCode.Application;
using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>
/// Round-trip tests for the canvas model operations (ADR 0002): every canvas
/// gesture is a WorkflowSpec edit, and the edited spec must survive the
/// YAML round trip (write → parse → spec) unchanged in its flow structure.
/// </summary>
public sealed class WorkflowCanvasOpsTests
{
    private readonly WorkflowYamlParser parser = new();

    private WorkflowSpec Spec() => WorkflowYamlWriter.ToSpec(this.parser.Parse(SampleWorkflows.ArchitectImplementerReviewer));

    private WorkflowSpec RoundTrip(WorkflowSpec spec) =>
        WorkflowYamlWriter.ToSpec(this.parser.Parse(WorkflowYamlWriter.Write(spec)));

    [Fact]
    public void AddNode_AppendsNode_AndSurvivesYamlRoundTrip()
    {
        var spec = this.Spec();
        var node = WorkflowCanvasOps.AddNode(spec);

        node.Id.ShouldBe("node-4");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer", "node-4"]);

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
        parsed.Edges.Select(e => (e.From, e.To, e.IsLoop)).ShouldBe(spec.Edges.Select(e => (e.From, e.To, e.IsLoop)));
    }

    [Fact]
    public void RemoveNode_RemovesNodeAndItsLoop_AndSurvivesYamlRoundTrip()
    {
        var spec = this.Spec();
        WorkflowCanvasOps.RemoveNode(spec, "code-reviewer").ShouldBeTrue();

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer"]);
        spec.Edges.ShouldNotContain(e => e.IsLoop);

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
        parsed.Edges.Select(e => (e.From, e.To, e.IsLoop)).ShouldBe(spec.Edges.Select(e => (e.From, e.To, e.IsLoop)));
    }

    [Fact]
    public void Connect_SelfLoop_IsRejected()
    {
        var spec = this.Spec();

        var result = WorkflowCanvasOps.Connect(spec, "implementer", "implementer");

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("itself");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer"]);
    }

    [Fact]
    public void Connect_ForwardSkip_ReordersTargetBehindSource_AndSurvivesYamlRoundTrip()
    {
        var spec = this.Spec();

        var result = WorkflowCanvasOps.Connect(spec, "architect", "code-reviewer");

        result.Success.ShouldBeTrue();
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "code-reviewer", "implementer"]);
        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "architect" && e.To == "code-reviewer");

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
        parsed.Edges.Select(e => (e.From, e.To, e.IsLoop)).ShouldBe(spec.Edges.Select(e => (e.From, e.To, e.IsLoop)));
    }

    [Fact]
    public void Connect_ForwardSkip_ThatBreaksALoop_DropsTheLoop_AndSurvivesYamlRoundTrip()
    {
        // Regression: moving "code-reviewer" (loop → "implementer") before
        // "implementer" would leave a forward-pointing loop, which the parser
        // rejects — the reorder must drop such loops instead.
        var spec = this.Spec();

        var result = WorkflowCanvasOps.Connect(spec, "architect", "code-reviewer");

        result.Success.ShouldBeTrue();
        result.Message.ShouldContain("removed");
        spec.Nodes.Single(n => n.Id == "code-reviewer").Question!.LoopTarget.ShouldBeNull();
        spec.Edges.ShouldNotContain(e => e.IsLoop);

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
        parsed.Edges.ShouldNotContain(e => e.IsLoop);
    }

    [Fact]
    public void Connect_AlreadySuccessor_IsANoOp()
    {
        var spec = this.Spec();

        var result = WorkflowCanvasOps.Connect(spec, "architect", "implementer");

        result.Success.ShouldBeTrue();
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer"]);
    }

    [Fact]
    public void Connect_BackEdge_WithoutQuestion_IsRejected()
    {
        var spec = this.Spec();
        // "implementer" has no question, so a back edge cannot be expressed.
        WorkflowCanvasOps.AddNode(spec);

        var result = WorkflowCanvasOps.Connect(spec, "node-4", "architect");

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("question");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer", "node-4"]);
    }

    [Fact]
    public void Connect_BackEdge_WithQuestion_SetsLoop_AndSurvivesYamlRoundTrip()
    {
        var spec = this.Spec();
        var newId = WorkflowCanvasOps.AddNode(spec).Id;
        var nodes = spec.Nodes.ToList();
        nodes[^1] = nodes[^1] with
        {
            Question = new QuestionNodeSpec("continue?", ["yes", "no"], "yes", "ask", null, null, 1),
        };
        spec.Nodes = nodes;

        var result = WorkflowCanvasOps.Connect(spec, newId, "architect");

        result.Success.ShouldBeTrue();
        var source = spec.Nodes.Single(n => n.Id == newId);
        source.Question!.LoopTarget.ShouldBe("architect");
        source.Question.LoopChoice.ShouldBe("yes");

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
        parsed.Edges.Select(e => (e.From, e.To, e.IsLoop)).ShouldBe(spec.Edges.Select(e => (e.From, e.To, e.IsLoop)));
    }

    [Fact]
    public void ClearLoop_RemovesLoopEdge_AndSurvivesYamlRoundTrip()
    {
        var spec = this.Spec();
        // The sample has a review loop from "code-reviewer" back to "implementer".
        WorkflowCanvasOps.ClearLoop(spec, "code-reviewer").ShouldBeTrue();

        spec.Edges.ShouldNotContain(e => e.IsLoop);
        spec.Nodes.Single(n => n.Id == "code-reviewer").Question!.LoopTarget.ShouldBeNull();

        var parsed = this.RoundTrip(spec);
        parsed.Edges.ShouldNotContain(e => e.IsLoop);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
    }

    [Fact]
    public void Connect_ClearLoop_Again_IsFalse()
    {
        var spec = this.Spec();
        WorkflowCanvasOps.ClearLoop(spec, "code-reviewer").ShouldBeTrue();
        WorkflowCanvasOps.ClearLoop(spec, "code-reviewer").ShouldBeFalse();
    }
}
