namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Layout;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>
/// Tests of the left sidebar navigation (issue #4): nav links, logo and
/// wordmark, the visible version number, and how the
/// menu buttons are wired.
/// </summary>
public sealed class SidebarNavigationTests : IDisposable
{
    private const string Shop = "00000000-0000-0000-0000-000000000001";
    private const string Blog = "00000000-0000-0000-0000-000000000002";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public SidebarNavigationTests()
    {
        this.context.AddAuthorization().SetAuthorized("Tess Tester");
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.Services.AddScoped<Todos>();
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.backend.Answers["GET api/projects"] = $$"""
            [{"id":"{{Shop}}","name":"Shop","description":"","repositoryCount":1,"backlogCount":1,"createdAt":"2027-01-01T10:00:00Z"},
             {"id":"{{Blog}}","name":"Blog","description":"","repositoryCount":1,"backlogCount":1,"createdAt":"2027-01-01T10:00:00Z"}]
            """;
    }

    public void Dispose() => this.context.Dispose();

    private IRenderedComponent<MainLayout> RenderLayout() => this.context.Render<MainLayout>();

    [Fact]
    public void Sidebar_ShowsNavLinksAndTheLogo_ThatLeadsToTheStart()
    {
        var cut = this.RenderLayout();

        cut.Markup.ShouldContain("Assistant");
        cut.FindAll(".af-sidebar .af-logo").ShouldHaveSingleItem();
        cut.FindAll(".af-wordmark").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Find(".af-sidebar .af-wordmark").TextContent.ShouldBe("AgentFlow Code");
        cut.Find(".af-sidebar a.af-brand").GetAttribute("href").ShouldBe("/"); // Issue #86: no entry of its own.
        cut.Find(".af-sidebar .af-brand .af-version").TextContent.ShouldBe(AppVersion.Value); // Below the name (issue #130).
        cut.Find(".af-nav").GetAttribute("aria-label").ShouldNotBeNullOrEmpty();
    }

    /// <summary>What is worked with belongs to one project and stands apart from what is set up (issue #60).</summary>
    [Fact]
    public void Menu_KeepsTheProject_AndThePageOfIt()
    {
        this.context.Services.GetRequiredService<NavigationManager>().NavigateTo($"projects/{Shop}/backlog");
        var cut = this.RenderLayout();

        cut.FindAll("[aria-label='Main navigation'] > a").Select(a => a.GetAttribute("title")).ShouldBe(
            ["TODOs", "Dashboard", "Backlog", "Process", "Repositories", "Pull requests", "Stages", "Runs"]);
        cut.Find(".af-nav > a.active").GetAttribute("href").ShouldBe($"projects/{Shop}/backlog");
        cut.FindAll(".af-project").ShouldBeEmpty(); // Chosen in the sub header of the page (issue #130).
        cut.Find(".af-sidebar-footer a").GetAttribute("href").ShouldBe($"projects/{Shop}/settings"); // At the very bottom (issue #97).
    }

    /// <summary>The choice of the project leads to the same page of the other one (issues #109, #130).</summary>
    [Theory]
    [InlineData($"projects/{Shop}", "")]
    [InlineData($"projects/{Shop}/backlog?view=board", "/backlog")]
    [InlineData($"projects/{Shop}/settings", "/settings")]
    [InlineData($"projects/{Shop}/settings/stages", "/settings/stages")]
    public void SubHeader_OffersTheSamePageOfAnotherProject(string page, string section)
    {
        this.context.Services.GetRequiredService<NavigationManager>().NavigateTo(page);
        var cut = this.context.Render<PageHead>(p => p.Add(h => h.Title, "A page").Add(h => h.ProjectId, Guid.Parse(Shop)).Add(h => h.ProjectName, "Shop"));

        cut.Find(".page-sub .af-project summary").TextContent.ShouldContain("Shop");
        cut.FindAll(".af-projects a").Select(a => a.GetAttribute("href")).ShouldBe([$"projects/{Blog}{section}", $"projects/{Shop}{section}"]);
        cut.Find(".af-projects a[aria-current]").TextContent.ShouldBe("Shop");
    }

    [Fact]
    public void SubHeader_OffersNoProject_WhereItWouldChangeNothing() =>
        this.context.Render<PageHead>(p => p.Add(h => h.Title, "Users")).FindAll(".af-project, .page-sub").ShouldBeEmpty();

    [Fact]
    public void Menu_WithoutAProject_LeadsToTheFirst_AndStaysWithoutAnApi()
    {
        this.backend.Answers["GET api/projects"] = "[]";
        this.RenderLayout().FindAll("[aria-label='Main navigation'] > a").Select(a => a.GetAttribute("title")).ShouldBe(["Create a project"]);

        this.backend.Answers.Remove("GET api/projects");
        this.context.DisposeComponentsAsync().GetAwaiter().GetResult(); // One page has one header.
        this.RenderLayout().FindAll("[aria-label='Main navigation'] > a").Select(a => a.GetAttribute("title")).ShouldBeEmpty();
    }

    /// <summary>The settings take the place of the menu, and there is a way back (issue #71).</summary>
    [Theory]
    [InlineData("projects", "Projects")] // Issue #98.
    [InlineData($"projects/{Shop}/settings", "Project settings")]
    [InlineData($"projects/{Shop}/settings/repositories", "Connected repositories")]
    [InlineData($"projects/{Shop}/settings/backlogs", "Connected backlogs")]
    [InlineData($"projects/{Shop}/settings/stages", "Stages")]
    [InlineData("workflows/00000000-0000-0000-0000-000000000009", "Workflows")]
    [InlineData("resources?add=GitHub", "Resources")]
    [InlineData("ai", "AI")]
    public void Settings_HaveTheirOwnMenu(string page, string chosen)
    {
        this.context.Services.GetRequiredService<NavigationManager>().NavigateTo(page);
        var cut = this.RenderLayout();

        var entries = cut.FindAll("[aria-label='Main navigation'] > a");
        entries.Skip(1).Select(a => a.GetAttribute("title")).ShouldBe(["Projects", "Project settings", "Connected repositories", "Connected backlogs", "Recurring work", "Stages", "Workflows", "Processes", "Resources", "Stage types", "Step types", "AI"]);
        entries[0].GetAttribute("title")!.ShouldStartWith("Back to ");
        cut.Find(".af-nav > a.active").GetAttribute("title").ShouldBe(chosen);
        cut.Find(".af-sidebar-footer a").ClassList.ShouldContain("active");
    }

    [Fact]
    public void Header_ShowsWhoIsSignedIn_AndOffersHelpAndToSignOut()
    {
        var cut = this.RenderLayout(); // Issue #36, #80.

        cut.FindAll(".af-main .af-version").ShouldBeEmpty();
        cut.Find(".af-main .af-help").GetAttribute("aria-label").ShouldBe("Help");
        cut.Find(".af-main .af-user-name").TextContent.ShouldContain("Tess Tester");
        cut.Find(".af-avatar").TextContent.ShouldBe("TT");
        cut.Find(".af-main .af-user-name").GetAttribute("href").ShouldBe("account"); // Issue #110: the own settings.
        cut.Find(".af-user-menu form[action='/sign-out'] button").TextContent.ShouldBe("Log out");
        cut.FindAll(".af-user-menu a").Select(a => a.GetAttribute("href")).ShouldBe(["account/appearance", "account/api-keys"], "users are for administrators");
        cut.Find(".af-top .af-language select[data-language]").GetAttribute("aria-label").ShouldBe("Language"); // Issue #130.
    }

    [Fact]
    public void Version_ComesFromWebAssemblyInformationalVersion()
    {
        AppVersion.Value.ShouldStartWith("1.0.0");
        AppVersion.Value.ShouldNotContain("+");
    }

    [Fact]
    public void Menu_NeedsNoServerEvents_BecauseItsLayoutIsStatic()
    {
        // Issue #32: the buttons had Blazor handlers, which never run in a
        // statically rendered layout. wwwroot/js/sidebar.js acts on data-nav.
        var cut = this.context.Render<MainLayout>();

        cut.Markup.ShouldNotContain("blazor:on");
        cut.Find(".af-collapse-toggle").GetAttribute("data-nav").ShouldBe("collapse");
        cut.FindAll("[data-nav=talk]").Count.ShouldBe(2); // In the menu, and in the bar of a phone.
        cut.Find(".af-hamburger").GetAttribute("data-nav").ShouldBe("menu");
        cut.Find(".af-backdrop").GetAttribute("data-nav").ShouldBe("close");
        cut.FindAll(".af-sidebar .af-nav > a").ShouldAllBe(a => a.HasAttribute("title"));
    }
}
