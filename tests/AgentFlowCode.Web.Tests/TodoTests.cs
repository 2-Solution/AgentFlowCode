namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Layout;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>What does not go on without a person is one list, and the header tells of it (issues #122, #128).</summary>
public sealed class TodoTests : IDisposable
{
    private const string Task = "00000000-0000-0000-0000-000000000051", Run = "00000000-0000-0000-0000-000000000052", Question = "00000000-0000-0000-0000-000000000053";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public TodoTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.context.Services.AddScoped<Todos>();
        this.backend.Answers["GET api/todos"] = $$"""
            {"runs":[{"runId":"{{Run}}","taskId":"{{Task}}","title":"Cart loses items","project":"Shop","run":{"state":"WaitingForUser","step":"Architect","since":"2027-01-01T10:00:00Z"} },
                     {"runId":"{{Question}}","taskId":"{{Task}}","title":"Old one","project":"Shop","run":{"state":"Failed","step":null,"since":"2027-01-01T10:00:00Z"} }],
             "broken":[{"kind":"stage","id":"{{Run}}","name":"live","projectId":"{{Task}}","project":"Shop","since":"2027-01-01T10:00:00Z"}]}
            """;
    }

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void Todos_AreAPlainList_ThatLeadsToTheirPages()
    {
        var sign = this.context.Render<TodoSign>();
        var cut = this.context.Render<TodosPage>();

        sign.WaitForAssertion(() => sign.Find("a.af-todo[href='todos']").GetAttribute("title").ShouldBe("3 TODOs"));
        cut.WaitForAssertion(() => cut.FindAll(".todos li > a").Select(a => a.GetAttribute("href")).ShouldBe([$"tasks/{Task}?run={Run}", $"projects/{Task}/stages", $"tasks/{Task}?run={Question}"]));
        cut.FindAll(".todos button").ShouldBeEmpty(); // Decided on the page beside it.

        this.backend.Answers["GET api/todos"] = """{"runs":[],"broken":[]}""";
        cut.InvokeAsync(() => this.context.Services.GetRequiredService<Todos>().ReadAsync());

        cut.WaitForAssertion(() => cut.Find(".todo-calm").TextContent.ShouldBe("No TODOs."));
        sign.FindAll(".af-todo").ShouldBeEmpty(); // Nothing to do takes no room.
    }

    [Fact]
    public void TheEntryWhosePageIsOpen_IsMarked_AlsoAfterTheNextOne()
    {
        var navigation = this.context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"tasks/{Task}?run={Run}");
        var cut = this.context.Render<TodoList>();
        cut.WaitForAssertion(() => cut.Find(".todos a[aria-current]").GetAttribute("href").ShouldBe($"tasks/{Task}?run={Run}"));

        navigation.NavigateTo($"projects/{Task}/stages");

        cut.WaitForAssertion(() => cut.FindAll(".todos a[aria-current]").ShouldHaveSingleItem().GetAttribute("href").ShouldBe($"projects/{Task}/stages"));
    }
}
