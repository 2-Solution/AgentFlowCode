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
        var node = StepCatalog.Insert(spec, StepCatalog.Implementer, spec.Nodes[^1].Id);

        node.Id.ShouldBe("implementer-2");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer", "implementer-2"]);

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
    public void Connect_Forward_IsTheWayOn_WithoutMovingSteps()
    {
        var spec = this.Spec();

        var result = WorkflowCanvasOps.Connect(spec, "architect", "code-reviewer");

        result.Success.ShouldBeTrue();
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer"]);
        spec.Edges.Where(e => e.From == "architect").ShouldHaveSingleItem().To.ShouldBe("code-reviewer");
        spec.Edges.ShouldContain(e => e.IsLoop && e.From == "code-reviewer"); // The loop still reaches the implementer.
        this.SameAfterRoundTrip(spec);
    }

    [Fact]
    public void RemoveEdge_EndsTheRunThere_AndNamesWhatIsLost()
    {
        var spec = this.Spec();
        WorkflowCanvasOps.ClearLoop(spec, "code-reviewer");

        var result = WorkflowCanvasOps.RemoveEdge(spec, spec.Edges.First(e => e.From == "architect"));

        result.Message.ShouldContain("Nothing leads to implementer, code-reviewer");
        spec.Edges.ShouldNotContain(e => e.From == "architect");
        Should.Throw<WorkflowParseException>(() => this.RoundTrip(spec)).Message.ShouldContain("'implementer' is not reached");

        WorkflowCanvasOps.Connect(spec, "architect", "implementer");
        this.SameAfterRoundTrip(spec);
    }

    [Fact]
    public void Connect_UpwardsInTheList_SortsIt_WhenItIsNoLoop()
    {
        var spec = this.Spec();
        WorkflowCanvasOps.RemoveEdge(spec, spec.Edges.First(e => e.From == "architect"));
        WorkflowCanvasOps.RemoveEdge(spec, spec.Edges.First(e => e.From == "implementer"));
        WorkflowCanvasOps.ClearLoop(spec, "code-reviewer");

        WorkflowCanvasOps.Connect(spec, "architect", "code-reviewer");
        WorkflowCanvasOps.Connect(spec, "code-reviewer", "implementer");

        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "code-reviewer", "implementer"]);
        this.SameAfterRoundTrip(spec);
    }

    [Fact]
    public void Decision_GetsAFurtherWay_AndRemovingAStepLeadsPastIt()
    {
        var spec = this.Spec();
        StepCatalog.Insert(spec, StepCatalog.Decision, null);

        spec.Edges.Where(e => e.From == "decision").Select(e => (e.To, e.Label)).ShouldBe([("implementer", "type: Bug"), ("architect", "else")]);
        WorkflowCanvasOps.Connect(spec, "decision", "code-reviewer").Success.ShouldBeTrue();
        spec.Edges.Count(e => e.From == "decision").ShouldBe(3);
        this.SameAfterRoundTrip(spec);

        WorkflowCanvasOps.RemoveNode(spec, "implementer");
        spec.Edges.Where(e => e.From == "decision").Select(e => e.To).ShouldBe(["code-reviewer", "code-reviewer", "architect"]);
        this.SameAfterRoundTrip(spec);

        WorkflowCanvasOps.RemoveEdge(spec, spec.Edges.First(e => e.Kind == WorkflowEdgeKind.Case));
        spec.Edges.Count(e => e.Kind == WorkflowEdgeKind.Case).ShouldBe(1);
    }

    private void SameAfterRoundTrip(WorkflowSpec spec) => this.RoundTrip(spec).Edges.ShouldBe(spec.Edges);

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
        StepCatalog.Insert(spec, StepCatalog.Implementer, spec.Nodes[^1].Id);

        var result = WorkflowCanvasOps.Connect(spec, "implementer-2", "architect");

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("question");
        spec.Nodes.Select(n => n.Id).ShouldBe(["architect", "implementer", "code-reviewer", "implementer-2"]);
    }

    [Fact]
    public void Connect_BackEdge_WithQuestion_SetsLoop_AndSurvivesYamlRoundTrip()
    {
        var spec = this.Spec();
        var newId = StepCatalog.Insert(spec, StepCatalog.Implementer, spec.Nodes[^1].Id).Id;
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

    // -------------------------------------------------- parallel (ADR 0017)

    [Fact]
    public void RoundTrip_ParallelSpec_PreservesForkAndEdges()
    {
        var spec = this.ParallelSpec();

        var fork = spec.Nodes.Single(n => n.Id == "review-fork");
        fork.Branches.ShouldNotBeNull().Count.ShouldBe(2);
        fork.Branches!.Select(b => b.Single().Id).ShouldBe(["code-review", "security-review"]);
        fork.AgentName.ShouldBeEmpty();

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
        parsed.Nodes.Single(n => n.Id == "review-fork").Branches!.Select(b => b.Single().Id)
            .ShouldBe(["code-review", "security-review"]);
        parsed.Edges.Select(e => (e.From, e.To, e.IsLoop)).ShouldBe(spec.Edges.Select(e => (e.From, e.To, e.IsLoop)));
    }

    [Fact]
    public void Edges_ParallelSpec_ContainsForkFanOutAndFanIn()
    {
        var spec = this.ParallelSpec();

        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "implementer" && e.To == "review-fork");
        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "review-fork" && e.To == "code-review");
        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "review-fork" && e.To == "security-review");
        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "code-review" && e.To == "consolidate");
        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "security-review" && e.To == "consolidate");
        spec.Edges.ShouldNotContain(e => !e.IsLoop && e.From == "implementer" && e.To == "consolidate");
    }

    [Fact]
    public void RemoveNode_BranchMember_RemovesItFromTheBranch()
    {
        var spec = MultiMemberBranchSpec();

        WorkflowCanvasOps.RemoveNode(spec, "a1").ShouldBeTrue();

        var fork = spec.Nodes.Single(n => n.Id == "fork");
        fork.Branches![0].Select(n => n.Id).ShouldBe(["a2"]);
        fork.Branches![1].Single().Id.ShouldBe("b1");
        spec.Edges.ShouldContain(e => !e.IsLoop && e.From == "a2" && e.To == "cons");

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Single(n => n.Id == "fork").Branches![0].Select(n => n.Id).ShouldBe(["a2"]);
    }

    [Fact]
    public void RemoveNode_AllBranchMembers_UnwrapsTheFork()
    {
        var spec = this.ParallelSpec();
        WorkflowCanvasOps.RemoveNode(spec, "code-review").ShouldBeTrue();

        // With one branch left the fork is no longer parallel: the remaining
        // branch nodes continue at its place in the sequence.
        spec.Nodes.ShouldNotContain(n => n.Id == "review-fork");
        spec.Nodes.Select(n => n.Id).ShouldBe(
            ["architect", "requirements-approval", "orchestrator", "implementer", "security-review", "consolidate", "final-architect", "ready-for-pr"]);

        WorkflowCanvasOps.RemoveNode(spec, "security-review").ShouldBeTrue();
        spec.Nodes.Select(n => n.Id).ShouldBe(
            ["architect", "requirements-approval", "orchestrator", "implementer", "consolidate", "final-architect", "ready-for-pr"]);

        var parsed = this.RoundTrip(spec);
        parsed.Nodes.Select(n => n.Id).ShouldBe(spec.Nodes.Select(n => n.Id));
    }

    [Fact]
    public void RemoveNode_Fork_RemovesForkAndBranches()
    {
        var spec = this.ParallelSpec();

        WorkflowCanvasOps.RemoveNode(spec, "review-fork").ShouldBeTrue();

        spec.Nodes.ShouldNotContain(n => n.Id == "review-fork");
        spec.Nodes.ShouldNotContain(n => n.Id == "code-review");
        spec.Nodes.ShouldNotContain(n => n.Id == "security-review");
        spec.Edges.ShouldNotContain(e => e.To == "code-review" || e.From == "review-fork");
    }

    [Fact]
    public void Connect_InsideBranch_IsRejected()
    {
        var spec = this.ParallelSpec();

        var result = WorkflowCanvasOps.Connect(spec, "code-review", "architect");

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("parallel branch", Case.Insensitive);
        spec.Nodes.Single(n => n.Id == "review-fork").Branches![0].Single().Id.ShouldBe("code-review");
    }

    [Fact]
    public void Connect_FromABranchEnd_LeadsOnFromTheWholeBlock()
    {
        var spec = this.ParallelSpec();

        WorkflowCanvasOps.Connect(spec, "code-review", "final-architect").Success.ShouldBeTrue();

        spec.Nodes.Single(n => n.Id == "review-fork").Flow.Next.ShouldBe("final-architect");
        spec.Edges.Where(e => e.To == "final-architect").Select(e => e.From).ShouldContain("security-review");
    }

    [Fact]
    public void ClearLoop_InsideBranch_ClearsTheBranchLoop()
    {
        var spec = this.ParallelSpec();
        var fork = spec.Nodes.Single(n => n.Id == "review-fork");
        var branches = fork.Branches!.ToList();
        // give the code-review branch node a branch-internal loop
        branches[0] =
        [
            branches[0][0] with
            {
                Question = new QuestionNodeSpec("iterate?", ["done", "again"], "done", "auto", "again", "code-review", 2),
            },
        ];
        spec.Nodes = [.. spec.Nodes.Select(n => n.Id == "review-fork" ? n with { Branches = branches } : n)];
        spec.Edges.ShouldContain(e => e.IsLoop && e.From == "code-review" && e.To == "code-review");

        WorkflowCanvasOps.ClearLoop(spec, "code-review").ShouldBeTrue();

        spec.Edges.ShouldNotContain(e => e.From == "code-review" && e.IsLoop);
        var parsed = this.RoundTrip(spec);
        parsed.Edges.ShouldNotContain(e => e.From == "code-review" && e.IsLoop);
    }

    [Fact]
    public void AddNode_WithForkPresent_UsesUniqueIdsAcrossBranches()
    {
        var spec = this.ParallelSpec();

        var node = StepCatalog.Insert(spec, StepCatalog.Implementer, spec.Nodes[^1].Id);

        node.Id.ShouldBe("implementer-2");
        this.RoundTrip(spec).Nodes.Select(n => n.Id).ShouldContain(node.Id);
    }

    private WorkflowSpec ParallelSpec() =>
        WorkflowYamlWriter.ToSpec(this.parser.Parse(SampleWorkflows.AgentFlowDefault));

    private WorkflowSpec MultiMemberBranchSpec() =>
        new(
            "multi-branch",
            "Multi-branch fork",
            "",
            "OnTaskCreated",
            null,
            [
                new WorkflowNodeSpec("impl", "Implementer", "implementer", "implementer", "stub", null, null),
                new WorkflowNodeSpec("fork", "Fork", "", "parallel", "parallel", null, null)
                {
                    Branches =
                    [
                        (IReadOnlyList<WorkflowNodeSpec>)
                        [
                            new WorkflowNodeSpec("a1", "A1", "a", "code-reviewer", "stub", null, null),
                            new WorkflowNodeSpec("a2", "A2", "a", "code-reviewer", "stub", null, null),
                        ],
                        (IReadOnlyList<WorkflowNodeSpec>)[
                            new WorkflowNodeSpec("b1", "B1", "b", "security-reviewer", "stub", null, null),
                        ],
                    ],
                },
                new WorkflowNodeSpec("cons", "Consolidate", "c", "consolidate", "stub", null, null),
            ]);
}
