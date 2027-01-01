namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Services;
using Shouldly;
using Xunit;

/// <summary>Filter and order of the task list.</summary>
public sealed class TaskListViewTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly TaskDto[] Tasks =
    [
        Task("a", 1, "Shop", "Completed"), Task("b", 2, "Shop", null), Task("C", 3, "Site", "WaitingForUser", "Approve plan"), Task("d", 4, "Site", "Running", "Implement"),
    ];

    private static TaskDto Task(string title, int minute, string project, string? state, string? step = null) => new(
        Guid.NewGuid(), title, string.Empty, Start.AddMinutes(minute), null, null, null, project, "flow", null, null,
        Run: state is null ? null : new TaskRunDto(state, step, Start.AddHours(1)));

    private static string Titles(TaskListView view) => string.Concat(view.Apply(Tasks).Select(t => t.Title));

    [Fact]
    public void Filters_GoTogether()
    {
        Titles(new TaskListView()).ShouldBe("dCba");
        Titles(new TaskListView(State: TaskListView.NotStarted)).ShouldBe("b");
        Titles(new TaskListView(Project: "Site")).ShouldBe("dC");
        Titles(new TaskListView(Search: "approve")).ShouldBe("C");
        Titles(new TaskListView(Search: "approve", Project: "Shop")).ShouldBeEmpty();
    }

    [Fact]
    public void Columns_SortBothWays()
    {
        var view = new TaskListView().SortBy("title");
        Titles(view).ShouldBe("abCd");
        Titles(view.SortBy("title")).ShouldBe("dCba");
        Titles(view.SortBy("state")).ShouldBe("Cdba"); // What needs a person comes first.
        Titles(view.SortBy("created")).ShouldBe("dCba");
    }
}
