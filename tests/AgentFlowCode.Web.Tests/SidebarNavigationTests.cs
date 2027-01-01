namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Components.Layout;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

/// <summary>
/// Tests of the left sidebar navigation (issue #4): nav links, logo and
/// wordmark, the visible version number, the desktop collapse toggle with
/// session persistence and the mobile hamburger drawer.
/// </summary>
public sealed class SidebarNavigationTests : IDisposable
{
    private readonly BunitContext context = new();
    private readonly BunitJSModuleInterop module;

    public SidebarNavigationTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.module = this.context.JSInterop.SetupModule("./Components/Layout/MainLayout.razor.js");
    }

    public void Dispose() => this.context.Dispose();

    private IRenderedComponent<MainLayout> RenderLayout() => this.context.Render<MainLayout>();

    [Fact]
    public void Sidebar_ShowsNavLinksLogoAndVersion()
    {
        var cut = this.RenderLayout();

        cut.FindAll(".af-sidebar .af-nav a").Count.ShouldBe(4);
        cut.Markup.ShouldContain("Tasks");
        cut.Markup.ShouldContain("Workflows");
        cut.Markup.ShouldContain("Inference Systems");
        cut.Markup.ShouldContain("Projects");
        cut.FindAll(".af-sidebar .af-logo").ShouldHaveSingleItem();
        cut.FindAll(".af-wordmark").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Markup.ShouldContain("AgentFlowCode");
        cut.Find(".af-sidebar .af-version").TextContent.ShouldBe($"v{AppVersion.Value}");
        cut.Find(".af-nav").GetAttribute("aria-label").ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Version_ComesFromWebAssemblyInformationalVersion()
    {
        AppVersion.Value.ShouldStartWith("1.0.0");
        AppVersion.Value.ShouldNotContain("+");
    }

    [Fact]
    public void CollapseToggle_HidesLabelsAndPersistsState()
    {
        var cut = this.RenderLayout();

        cut.Find(".af-collapse-toggle").Click();

        cut.Find(".af-sidebar").ClassList.ShouldContain("is-collapsed");
        cut.Find(".af-collapse-toggle").GetAttribute("aria-expanded").ShouldBe("false");
        cut.FindAll(".af-nav-label").Count.ShouldBe(0);
        cut.FindAll(".af-sidebar .af-wordmark").Count.ShouldBe(0);
        // Icons stay visible and the collapsed links carry a tooltip.
        cut.FindAll(".af-sidebar .af-nav a svg").Count.ShouldBe(4);
        cut.FindAll(".af-sidebar .af-nav a").First().GetAttribute("title").ShouldBe("Tasks");

        this.module.VerifyInvoke("setSidebarCollapsed").Arguments[0].ShouldBe(true);
    }

    [Fact]
    public void ExpandToggle_RestoresLabels()
    {
        var cut = this.RenderLayout();

        cut.Find(".af-collapse-toggle").Click();
        cut.Find(".af-collapse-toggle").Click();

        cut.Find(".af-sidebar").ClassList.ShouldNotContain("is-collapsed");
        cut.FindAll(".af-nav-label").Count.ShouldBe(4);
        cut.FindAll(".af-wordmark").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Find(".af-collapse-toggle").GetAttribute("aria-expanded").ShouldBe("true");
    }

    [Fact]
    public void CollapsedState_IsRestoredFromStorage()
    {
        this.module.Setup<bool>("getSidebarCollapsed").SetResult(true);

        var cut = this.RenderLayout();

        cut.Find(".af-sidebar").ClassList.ShouldContain("is-collapsed");
        cut.FindAll(".af-nav-label").Count.ShouldBe(0);
    }

    [Fact]
    public void Hamburger_TogglesMobileDrawer()
    {
        var cut = this.RenderLayout();

        var hamburger = cut.Find(".af-hamburger");
        hamburger.GetAttribute("aria-expanded").ShouldBe("false");
        hamburger.GetAttribute("aria-label").ShouldNotBeNullOrEmpty();
        cut.Find(".af-shell").ClassList.ShouldNotContain("af-nav-open");

        hamburger.Click();

        cut.Find(".af-shell").ClassList.ShouldContain("af-nav-open");
        cut.Find(".af-hamburger").GetAttribute("aria-expanded").ShouldBe("true");

        cut.Find(".af-backdrop").Click();

        cut.Find(".af-shell").ClassList.ShouldNotContain("af-nav-open");
        cut.Find(".af-hamburger").GetAttribute("aria-expanded").ShouldBe("false");
    }

    [Fact]
    public void MobileDrawer_ClosesOnEscape()
    {
        var cut = this.RenderLayout();

        cut.Find(".af-hamburger").Click();
        cut.Find(".af-shell").ClassList.ShouldContain("af-nav-open");

        cut.Find(".af-shell").KeyDown("Escape");

        cut.Find(".af-shell").ClassList.ShouldNotContain("af-nav-open");
    }
}
