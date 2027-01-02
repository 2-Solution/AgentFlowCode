namespace AgentFlowCode.UnitTests;

using AgentFlowCode.Application;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>Filter and order of the list of runs (issue #77).</summary>
public sealed class RunListViewTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly RunListEntry[] Runs =
    [
        Run("a", 1, "Shop", RunState.Completed), Run("b", 2, "Shop", RunState.Failed), Run("C", 3, "Site", RunState.WaitingForUser), Run("d", 4, "Site", RunState.Running),
    ];

    private static RunListEntry Run(string title, int minute, string project, RunState state) => new(Guid.NewGuid(), Guid.NewGuid(), title, $"#{minute}", project, "flow", state, Start.AddMinutes(minute), null);

    private static string Titles(RunListView view) => string.Concat(view.Apply(Runs).Select(r => r.Title));

    [Fact]
    public void Filters_GoTogether()
    {
        Titles(new RunListView()).ShouldBe("dCba");
        Titles(new RunListView(State: "Failed")).ShouldBe("b");
        Titles(new RunListView(Project: "Site")).ShouldBe("dC");
        Titles(new RunListView(Search: "#3")).ShouldBe("C");
        Titles(new RunListView(Search: "#3", Project: "Shop")).ShouldBeEmpty();
    }

    [Fact]
    public void Columns_SortBothWays()
    {
        var view = new RunListView().SortBy("title");
        Titles(view).ShouldBe("abCd");
        Titles(view.SortBy("title")).ShouldBe("dCba");
        Titles(view.SortBy("state")).ShouldBe("Cbda"); // What needs a person comes first.
        Titles(view.SortBy("started")).ShouldBe("dCba");
    }
}
