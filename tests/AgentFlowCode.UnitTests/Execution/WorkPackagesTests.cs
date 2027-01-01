namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using Shouldly;
using Xunit;

/// <summary>Splitting work among implementers (issue #39, ADR 0048).</summary>
public sealed class WorkPackagesTests
{
    [Fact]
    public void Groups_KeepDependenciesAndCommonFilesApart()
    {
        WorkPackage[] all = [new("A", "a", ["x"]), new("B", "b", ["x"]), new("C", "c", ["y"]), new("D", "d", DependsOn: ["a"])];

        WorkPackages.Groups(all).Select(g => string.Concat(g.Select(p => p.Title))).ShouldBe(["AC", "BD"]);
    }

    [Fact]
    public void Circle_IsWorkedOff() =>
        WorkPackages.Groups([new("A", "a", DependsOn: ["B"]), new("B", "b", DependsOn: ["A"])]).Select(g => g.Single().Title).ShouldBe(["A", "B"]);

    [Theory]
    [InlineData("no block")]
    [InlineData("```work-packages\nnot json\n```")]
    [InlineData("```work-packages\n{\"packages\":[{\"title\":\"A\"}]}\n```")]
    [InlineData("```work-packages\n{\"packages\":[{\"title\":\"A\",\"task\":\"a\"},{\"title\":\"a\",\"task\":\"b\"}]}\n```")]
    public void UnreadablePlan_LeavesAllToOneImplementer(string answer) => WorkPackages.Read(answer).ShouldBeEmpty();
}
