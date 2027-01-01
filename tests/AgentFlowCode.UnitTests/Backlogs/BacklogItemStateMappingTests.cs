namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>
/// The internal item-state vocabulary is the single mapping point for
/// source-specific states (ADR 0023): GitHub, Azure DevOps and local items
/// map onto Open/InProgress/Done/Closed here — and unknown states degrade
/// to Open, never to an exclusion from automation.
/// </summary>
public sealed class BacklogItemStateMappingTests
{
    [Theory]
    [InlineData("open", BacklogItemState.Open)]
    [InlineData("closed", BacklogItemState.Closed)]
    [InlineData(null, BacklogItemState.Open)]
    [InlineData("something_new", BacklogItemState.Open)]
    public void GitHub_StateMaps(string? issueState, BacklogItemState expected) =>
        BacklogItemStateMapping.FromGitHub(issueState).ShouldBe(expected);

    [Theory]
    [InlineData("New", BacklogItemState.Open)]
    [InlineData("Active", BacklogItemState.Open)]
    [InlineData("Proposed", BacklogItemState.Open)]
    [InlineData("Resolved", BacklogItemState.InProgress)]
    [InlineData("Committed", BacklogItemState.InProgress)]
    [InlineData("Closed", BacklogItemState.Closed)]
    [InlineData("Done", BacklogItemState.Closed)]
    [InlineData("Removed", BacklogItemState.Closed)]
    [InlineData(null, BacklogItemState.Open)]
    [InlineData("Custom Process State", BacklogItemState.Open)]
    public void AzureDevOps_SystemStateMaps(string? systemState, BacklogItemState expected) =>
        BacklogItemStateMapping.FromAzureDevOps(systemState).ShouldBe(expected);

    [Fact]
    public void LocalAndUnknownSources_MapToOpen()
    {
        BacklogItemStateMapping.FromLocal().ShouldBe(BacklogItemState.Open);
        BacklogItemStateMapping.FromUnknownSource().ShouldBe(BacklogItemState.Open);
    }

    [Fact]
    public void ProjectAutomationSettings_Defaults_MakeEveryIssueATask()
    {
        var defaults = ProjectAutomationSettings.Default;

        defaults.AutoCreateTasks.ShouldBeTrue();
        defaults.RequiredItemState.ShouldBe(BacklogItemState.Open);
        defaults.StartMode.ShouldBe(TaskStartMode.Manual);
    }
}
