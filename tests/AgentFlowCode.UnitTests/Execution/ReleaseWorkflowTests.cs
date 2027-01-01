namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>The workflow behind the button "Release" (issue #81).</summary>
public sealed class ReleaseWorkflowTests
{
    [Theory]
    [InlineData(false, null, null, "release")]
    [InlineData(true, null, null, "approval release")]
    [InlineData(false, "https://s", null, "release verify")]
    [InlineData(true, "https://s", "make back", "approval release verify back")]
    public void FollowsTheRulesOfTheStage(bool approval, string? address, string? back, string steps)
    {
        var stage = new ProjectStage { Name = "live: \"EU\" #1", ReachedBy = StageReach.Ssh, NeedsApproval = approval, Address = address, RollbackCommand = back };

        var model = new WorkflowYamlParser().Parse(ReleaseWorkflow.YamlOf(stage));

        string.Join(' ', model.Actions.Select(a => a.Id)).ShouldBe(steps);
        model.Actions.Where(a => a.System is not null).ShouldAllBe(a => a.System!.Stage == stage.Name);
        model.Title.ShouldBe($"Release to {stage.Name}");
    }

    [Fact]
    public void OneThatAPersonChanged_StaysTheirs()
    {
        var stage = new ProjectStage { Name = "live" };
        var then = ReleaseWorkflow.YamlOf(stage);
        (stage.Name, stage.NeedsApproval) = ("production", true);

        ReleaseWorkflow.IsUntouched(stage, then, "live").ShouldBeTrue();
        ReleaseWorkflow.IsUntouched(stage, then.Replace("title: Release\n", "title: Ship it\n"), "live").ShouldBeFalse();
    }
}
