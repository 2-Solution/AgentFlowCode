namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Services;
using Shouldly;
using Xunit;

/// <summary>A backlog as a tree and as columns (issue #74).</summary>
public sealed class BacklogViewTests
{
    private static readonly BacklogItemDto Epic = Item("epic", null), Done = Item("done part", Epic, "Done"), Open = Item("open part", Epic), Alone = Item("alone", null);
    private static readonly BacklogItemDto[] All = [Open, Alone, Epic, Done];

    private static BacklogItemDto Item(string title, BacklogItemDto? parent, string state = "Open") => new(Guid.NewGuid(), null, "Story", title, null, default, state, ParentId: parent?.Id);

    private static string[] Titles(BacklogView view, params Guid[] folded) => [.. view.Rows(All, folded.ToHashSet()).Select(r => new string('-', r.Depth) + r.Item.Title)];

    [Fact]
    public void Parts_StandBelowTheWhole()
    {
        Titles(new BacklogView()).ShouldBe(["alone", "epic", "-open part"]);
        Titles(new BacklogView(State: "all")).ShouldBe(["alone", "epic", "-open part", "-done part"]);
        new BacklogView().Rows(All, new HashSet<Guid>()).Single(r => r.Item == Epic).ShouldSatisfyAllConditions(r => r.Parts.ShouldBe(2), r => r.PartsDone.ShouldBe(1));
        Titles(new BacklogView(), Epic.Id).ShouldBe(["alone", "epic"]);
    }

    [Fact]
    public void AMatch_IsShownWithWhatItIsAPartOf_AlsoWhenThatIsFolded() =>
        Titles(new BacklogView("DONE", "all"), Epic.Id).ShouldBe(["epic", "-done part"]);

    [Fact]
    public void ACircle_LosesNothing()
    {
        var (a, b) = (Item("a", null), Item("b", null));
        (a, b) = (a with { ParentId = b.Id }, b with { ParentId = a.Id });
        new BacklogView().Rows([a, b], new HashSet<Guid>()).Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("Open", false, "Open")]
    [InlineData("Open", true, "InProgress")] // A run has started, whatever the ticket says.
    [InlineData("InProgress", false, "InProgress")]
    [InlineData("Done", true, "Done")]
    [InlineData("Closed", false, "Done")]
    public void TheColumn_FollowsTicketAndRun(string state, bool hasRun, string lane) =>
        BacklogView.LaneOf(Item("x", null, state) with { Run = hasRun ? new TaskRunDto("Running", null, default) : null }).ShouldBe(lane);
}
