namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Layout;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests of the left sidebar navigation (issue #4): nav links, logo and
/// wordmark, the visible version number, and how the
/// menu buttons are wired.
/// </summary>
public sealed class SidebarNavigationTests : IDisposable
{
    private readonly BunitContext context = new();

    public SidebarNavigationTests()
    {
        this.context.AddAuthorization().SetAuthorized("Tess Tester");
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public void Dispose() => this.context.Dispose();

    private IRenderedComponent<MainLayout> RenderLayout() => this.context.Render<MainLayout>();

    [Fact]
    public void Sidebar_ShowsNavLinksLogoAndVersion()
    {
        var cut = this.RenderLayout();

        cut.FindAll(".af-sidebar .af-nav a").Count.ShouldBe(6);
        cut.Markup.ShouldContain("Tasks");
        cut.Markup.ShouldContain("Workflows");
        cut.Markup.ShouldContain("Talk to the AI");
        cut.Markup.ShouldContain("Projects");
        cut.FindAll(".af-sidebar .af-logo").ShouldHaveSingleItem();
        cut.FindAll(".af-wordmark").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Markup.ShouldContain("AgentFlowCode");
        cut.Find(".af-sidebar .af-version").TextContent.ShouldBe($"v{AppVersion.Value}");
        cut.Find(".af-nav").GetAttribute("aria-label").ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Sidebar_ShowsWhoIsSignedIn_AndOffersToSignOut()
    {
        var cut = this.RenderLayout(); // Issue #36.

        cut.Find(".af-user-name").TextContent.ShouldContain("Tess Tester");
        cut.Find(".af-avatar").TextContent.ShouldBe("TT");
        cut.Find("form[action='/sign-out'] button").GetAttribute("aria-label").ShouldBe("Sign out");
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
        cut.FindAll(".af-sidebar .af-nav a").ShouldAllBe(a => a.HasAttribute("title"));
    }
}
