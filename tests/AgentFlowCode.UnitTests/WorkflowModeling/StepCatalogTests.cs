namespace AgentFlowCode.UnitTests.WorkflowModeling;

using AgentFlowCode.Application;
using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>Types of steps and their order (issue #34, ADR 0037).</summary>
public sealed class StepCatalogTests
{
    [Fact]
    public void EveryFollower_IsInTheCatalog_AndEveryTypeIsReachable()
    {
        var keys = StepCatalog.All.Select(t => t.Key).ToList();

        keys.ShouldBeUnique();
        StepCatalog.All.SelectMany(t => t.Next).Except(keys).ShouldBeEmpty();
        keys.Except(StepCatalog.All.SelectMany(t => t.Next)).ShouldBe([StepCatalog.Decision, StepCatalog.Notify, StepCatalog.OwnAgent, StepCatalog.Triage], ignoreOrder: true);
    }

    [Fact]
    public void DefaultWorkflow_HasNoUnusualOrder_AndEveryStepHasAType()
    {
        var spec = WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse(SampleWorkflows.AgentFlowDefault));

        StepCatalog.Unusual(spec).ShouldBeEmpty();
        spec.Nodes.Select(n => StepCatalog.TypeOf(n)?.Key).ShouldNotContain((string?)null);
        StepCatalog.TypeOf(spec.Nodes.Single(n => n.Id == "final-architect"))!.Key.ShouldBe(StepCatalog.Verification);
    }

    /// <summary>Whoever only follows the suggestions ends with a valid workflow, whatever the path.</summary>
    [Fact]
    public void EveryPathOfSuggestions_IsAValidWorkflow()
    {
        var checkedPaths = 0;
        void Walk(WorkflowSpec spec, int depth)
        {
            var after = spec.Nodes.Count == 0 ? null : spec.Nodes[^1].Id;
            foreach (var type in StepCatalog.NextFor(spec, after))
            {
                var next = spec with { Nodes = [.. spec.Nodes.Select(n => n with { })] };
                var node = StepCatalog.Insert(next, type.Key, after);
                if (node.System is { Operation: SystemOperation.Checks } checks)
                {
                    node.System = checks with { Commands = ["make test"] };
                }

                StepCatalog.TypeOf(node)!.Key.ShouldBe(type.Key);
                var yaml = WorkflowYamlWriter.Write(next);
                Should.NotThrow(() => new WorkflowYamlParser().Parse(yaml), yaml);
                StepCatalog.Unusual(next).ShouldBeEmpty();
                checkedPaths++;
                if (depth > 1)
                {
                    Walk(next, depth - 1);
                }
            }
        }

        Walk(new WorkflowSpec { Id = "w", Title = "W", Description = "d" }, 5);

        checkedPaths.ShouldBeGreaterThan(300);
    }

    [Fact]
    public void Suggestions_ThatFitTheNextStep_ComeFirst_AndMergeNeedsAPullRequest()
    {
        var spec = new WorkflowSpec { Id = "w", Title = "W" };
        StepCatalog.Insert(spec, StepCatalog.Implementer, null);
        StepCatalog.Insert(spec, StepCatalog.Consolidate, "implementer");

        StepCatalog.NextFor(spec, "implementer").Select(t => t.Key).Take(3)
            .ShouldBe([StepCatalog.Reviews, StepCatalog.CodeReview, StepCatalog.SecurityReview]);
        StepCatalog.NextFor(spec, "consolidate").Select(t => t.Key).ShouldNotContain(StepCatalog.Merge);
        StepCatalog.Unusual(spec).Single().ShouldContain("consolidate");
    }

    [Fact]
    public void Rollback_IsTheWayOfAFailedStage_NotTheNextStep()
    {
        var spec = new WorkflowSpec("w", "w", string.Empty, "OnTaskCreated", null, []);
        string? last = null;
        foreach (var key in new[] { StepCatalog.Implementer, StepCatalog.Deploy, StepCatalog.VerifyStage, StepCatalog.Done })
        {
            last = StepCatalog.Insert(spec, key, last).Id;
        }

        StepCatalog.Insert(spec, StepCatalog.Rollback, "verify-stage");

        spec.Edges.Where(e => e.From == "verify-stage").Select(e => (e.To, e.Kind)).ShouldBe(
            [("done", WorkflowEdgeKind.Next), ("rollback", WorkflowEdgeKind.Failure)], ignoreOrder: true);
        new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(spec)).Actions.Single(a => a.Id == "rollback").System!.Stage.ShouldBe("staging");
    }
}
