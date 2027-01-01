namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Services.RunView;
using Shouldly;
using Xunit;

/// <summary>The rows of the table of steps (issue #93): the same for a run and for the designer.</summary>
public sealed class StepRowsTests
{
    private static GraphNodeDto Node(string id, bool isParallel = false) => new(id, id.ToUpperInvariant(), "implementer", id, "stub", false, "Pending", isParallel);

    [Fact]
    public void ParallelSteps_AreTogether_AndTheStepBehindThemIsNot()
    {
        var graph = new GraphDto("w", "W", "", "OnTaskCreated",
            [Node("a"), Node("fork", true), Node("b1"), Node("b2"), Node("c"), Node("end")],
            [new("a", "fork", null, false), new("fork", "b1", null, false), new("b1", "b2", null, false), new("fork", "c", null, false),
             new("b2", "end", null, false), new("c", "end", null, false), new("end", "a", "changes", true)], "");

        var rows = StepRows.Of(graph);

        rows.Select(r => r.Id).ShouldBe(["a", "b1", "b2", "c", "end"]);
        rows.Where(r => r.IsTogether).Select(r => r.Id).ShouldBe(["b1", "b2", "c"]);
        rows[0].Next.ShouldBe(["B1", "C"]);
        rows[^1].Before.ShouldBe(["b2", "c"], ignoreOrder: true);
        rows[^1].Back.ShouldBe(["A (changes)"]);
    }

    [Fact]
    public void Designer_ShowsTheStepsOfABlock_BelowIt()
    {
        var spec = new WorkflowSpec { Id = "w", Title = "W" };
        StepCatalog.Insert(spec, StepCatalog.Implementer, null);
        var block = StepCatalog.Insert(spec, StepCatalog.Reviews, spec.Nodes[0].Id);

        var rows = StepRows.Of(spec);

        rows.Count(r => r.IsTogether).ShouldBe(block.Branches!.Sum(b => b.Count));
        rows.Select(r => r.Id).ShouldBeUnique();
        rows.Single(r => r.Id == block.Id).IsTogether.ShouldBeFalse();
    }
}
