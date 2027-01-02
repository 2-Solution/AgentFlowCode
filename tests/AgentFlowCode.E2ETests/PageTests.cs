namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>Every page, on a desk and on a phone; the menu; signing in.</summary>
public sealed class PageTests(RunningApp app) : BrowserTest(app)
{
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public Task EveryPage_IsReadable_WithoutErrors(int width, int height) => this.InBrowserAsync(async page =>
    {
        var (project, name, _) = await this.App.ProjectAsync();
        foreach (var path in new[] { "/", "/dashboard", "/todos", "/stage-types", "/step-types", "/step-types/new", "/account", "/users", "/tasks", "/projects", $"/projects/{project}", $"/projects/{project}/backlog", $"/projects/{project}/backlog?view=board", $"/projects/{project}/repositories", $"/projects/{project}/pull-requests", $"/projects/{project}/runs", $"/projects/{project}/settings/repositories", $"/projects/{project}/settings/backlogs", $"/projects/{project}/runs", $"/projects/{project}/stages", $"/projects/{project}/settings/stages", $"/projects/{project}/settings", "/workflows", "/resources", "/ai", "/account/appearance", "/account/api-keys" })
        {
            await OpenAsync(page, path);
            await LooksRightAsync(page);
            await Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
        }
    }, width, height);

    [Fact]
    public Task Menu_KeepsItsFooterInView_AndStaysCollapsed() => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, "/workflows");
        var menu = page.Locator(".af-sidebar");
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        (await RestAsync(async () => (await BoxAsync(menu)).Width)).ShouldBeLessThan(100); // It makes room for the conversation.
        await page.ClickAsync("[data-nav=talk-close]");
        await RestAsync(async () => (await BoxAsync(menu)).Width);
        var wide = (await BoxAsync(menu)).Width;
        await page.EvaluateAsync("() => scrollTo(0, 99999)");
        var footer = await BoxAsync(page.Locator(".af-sidebar-footer"));
        (footer.Y + footer.Height).ShouldBeLessThanOrEqualTo(700);

        await page.ClickAsync(".af-collapse-toggle");
        await RestAsync(async () => (await BoxAsync(menu)).Width);
        (await BoxAsync(menu)).Width.ShouldBeLessThan(wide / 2);
        await SettingsAsync(page, "Resources");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Resources");
        await page.ReloadAsync();
        (await BoxAsync(menu)).Width.ShouldBeLessThan(wide / 2);
        await page.ClickAsync(".af-collapse-toggle");
        (await RestAsync(async () => (await BoxAsync(menu)).Width)).ShouldBe(wide, 1);
    }, 1440, 700);

    [Fact]
    public Task Menu_OnAPhone_OpensAndClosesWithEscape() => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, "/tasks");
        Task<double> Left() => RestAsync(async () => (await BoxAsync(page.Locator(".af-sidebar"))).X);
        (await Left()).ShouldBeLessThan(0);
        await page.ClickAsync(".af-hamburger[data-nav=menu]");
        (await Left()).ShouldBe(0);
        await page.Keyboard.PressAsync("Escape");
        (await Left()).ShouldBeLessThan(0);
        await page.ClickAsync(".af-hamburger[data-nav=menu]");
        (await Left()).ShouldBe(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync(); // Issue #104.
        (await Left()).ShouldBeLessThan(0);
    }, 390, 844);

    [Fact]
    public Task SignIn_RefusesAWrongPassword_AndADisabledPersonIsOut() => this.InBrowserAsync(async page =>
    {
        var user = RunningApp.Unique("mia").Replace(' ', '-');
        var id = (await this.App.PostAsync("users", new { userName = user, displayName = "Mia Member", password = "another long password", isAdmin = false })).GetProperty("id").GetString();

        async Task SignInAsync(string password)
        {
            await page.FillAsync("#user", user);
            await page.FillAsync("#password", password);
            await page.ClickAsync("button[type=submit]");
        }

        await page.GotoAsync("/projects");
        await Expect(page.Locator("#user")).ToBeVisibleAsync();
        await SignInAsync("wrong wrong wrong");
        await Expect(page.Locator(".error-text")).ToBeVisibleAsync();
        await SignInAsync("another long password");
        await Expect(page.Locator(".af-user-name")).ToContainTextAsync("Mia Member");
        await OpenAsync(page, "/workflows");
        await page.GetByRole(AriaRole.Button, new() { Name = "New workflow" }).ClickAsync();
        await page.FillAsync("#wf-name", "Mine");

        (await this.App.Api.PutAsync($"users/{id}", System.Net.Http.Json.JsonContent.Create(new { isDisabled = true }))).EnsureSuccessStatusCode();

        // The open page does not break, it leads to the sign-in (issue #115).
        await page.GetByRole(AriaRole.Button, new() { Name = "Create and open" }).ClickAsync();
        await Expect(page.Locator("#user")).ToBeVisibleAsync();
        page.Url.ShouldContain("workflows", Case.Insensitive);
        await page.GotoAsync("/projects");
        await Expect(page.Locator("#user")).ToBeVisibleAsync();
    }, signedIn: false);

    [Fact]
    public Task SignOut_LeavesNothingOpen() => this.InBrowserAsync(async page =>
    {
        await page.GotoAsync("/projects");
        await page.FillAsync("#user", RunningApp.Admin);
        await page.FillAsync("#password", RunningApp.Password);
        await page.ClickAsync("button[type=submit]");
        await page.ClickAsync(".af-user-menu summary"); // Issue #110.
        await page.GetByRole(AriaRole.Button, new() { Name = "Log out" }).ClickAsync();
        await Expect(page.Locator("#user")).ToBeVisibleAsync();
        await page.GotoAsync("/projects");
        await Expect(page.Locator("#user")).ToBeVisibleAsync();
    }, signedIn: false);
}
