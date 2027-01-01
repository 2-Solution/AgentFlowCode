namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Services.RunView;
using Shouldly;
using Xunit;

/// <summary>A step says at a glance who does it (issue #89).</summary>
public sealed class StepActorsTests
{
    public static TheoryData<string> Types => [.. StepCatalog.All.Select(t => t.Key)];

    /// <summary>The list of steps to add must not promise something else than the chart shows afterwards.</summary>
    [Theory]
    [MemberData(nameof(Types))]
    public void TheListOfSteps_SaysTheSame_AsTheStepInTheChart(string key)
    {
        var spec = new WorkflowSpec("w", "W", "", "OnTaskCreated", null, []);

        var node = StepCatalog.Insert(spec, key, null);

        StepActors.Of(node).ShouldBe(StepActors.Of(StepCatalog.Get(key)));
    }

    [Fact]
    public void ADecisionByFacts_IsNotAnAgent() => StepActors.Of("decision", "decision", false).ShouldBe(RunCardKind.System);
}
