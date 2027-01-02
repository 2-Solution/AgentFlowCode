namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>The TODOs as a page and beside the page of an entry (issue #128).</summary>
public sealed class TodoTests(RunningApp app) : BrowserTest(app)
{
    [Fact]
    public Task Todos_StandAtTheLeftOfThePageTheyOpen_AndSwitchWithTheAssistant() => this.InBrowserAsync(async page =>
    {
        var (first, _) = await this.App.RunAsync();
        var (second, _) = await this.App.RunAsync();
        var patient = new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 };
        ILocator Entry(string box, string task) => page.Locator($"{box} .todos a[href^='tasks/{task}']");
        var dock = page.Locator(".af-dock");
        Task StillAsync() => page.WaitForFunctionAsync("() => !document.querySelector('.af-shell').hasAttribute('data-moving')");

        // The header leads to the list, which stands alone.
        await OpenAsync(page, "/dashboard");
        await Expect(page.Locator(".af-todo")).ToBeVisibleAsync(patient);
        await page.ClickAsync(".af-todo");
        await page.WaitForURLAsync("**/todos");
        await Expect(Entry(".af-main", first)).ToBeVisibleAsync(patient);
        await Expect(Entry(".af-main", second)).ToBeVisibleAsync(patient);
        await Expect(dock).ToBeHiddenAsync();
        await LooksRightAsync(page);
        await ShotAsync(page, "list");

        // The page of an entry opens at the right, the list goes to the left and stays for the next one.
        await Entry(".af-main", first).ClickAsync();
        await page.WaitForURLAsync($"**/tasks/{first}?run=*");
        await Expect(Entry(".af-dock", first)).ToHaveAttributeAsync("aria-current", "page");
        await StillAsync();
        (await page.EvaluateAsync<bool>("() => document.querySelector('.af-dock').getBoundingClientRect().right <= document.querySelector('.af-main').getBoundingClientRect().left + 1")).ShouldBeTrue();
        await LooksRightAsync(page);
        await ShotAsync(page, "beside");
        await Entry(".af-dock", second).ClickAsync();
        await page.WaitForURLAsync($"**/tasks/{second}?run=*");
        await Expect(Entry(".af-dock", second)).ToHaveAttributeAsync("aria-current", "page");
        await Expect(dock).ToBeVisibleAsync();

        // The assistant in the same place and back; a half-written text is not lost, and loading again keeps the choice.
        await dock.GetByRole(AriaRole.Button, new() { Name = "Assistant" }).ClickAsync();
        await dock.Locator(".talk-compose textarea").FillAsync("Why does it ask?");
        await Expect(dock.Locator(".todos")).ToBeHiddenAsync();
        await ShotAsync(page, "assistant");
        await dock.GetByRole(AriaRole.Button, new() { Name = "TODOs" }).ClickAsync();
        await Expect(dock.Locator(".todos")).ToBeVisibleAsync();
        await Expect(dock.Locator(".talk-compose")).ToBeHiddenAsync();
        await dock.GetByRole(AriaRole.Button, new() { Name = "Assistant" }).ClickAsync();
        await Expect(dock.Locator(".talk-compose textarea")).ToHaveValueAsync("Why does it ask?");
        await dock.GetByRole(AriaRole.Button, new() { Name = "TODOs" }).ClickAsync();
        await page.ReloadAsync();
        await Expect(Entry(".af-dock", second)).ToBeVisibleAsync(patient);

        // Without the page there is the list again, and the talk can stand beside it.
        await page.GetByText("Close page").ClickAsync();
        await page.WaitForURLAsync("**/todos");
        await Expect(Entry(".af-main", first)).ToBeVisibleAsync();
        await Expect(dock).ToBeHiddenAsync();
        await StillAsync();
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await Expect(dock.Locator(".talk-compose")).ToBeVisibleAsync();
        await Expect(Entry(".af-main", first)).ToBeVisibleAsync();
    });

    /// <summary>Without room for both the page is seen, and the list is one click away.</summary>
    [Fact]
    public Task Todos_InASmallWindow_LeadToThePageAlone() => this.InBrowserAsync(async page =>
    {
        var (task, _) = await this.App.RunAsync();
        await OpenAsync(page, "/todos");
        await page.Locator($".af-main .todos a[href^='tasks/{task}']").ClickAsync(new() { Timeout = 30_000 });
        await page.WaitForURLAsync($"**/tasks/{task}?run=*");
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();
        await LooksRightAsync(page);
        await page.ClickAsync(".af-todo");
        await page.WaitForURLAsync("**/todos");
        await LooksRightAsync(page);
    }, 390, 844);

    /// <summary>Pictures for a person who wants to look at it: SHOTS names the folder.</summary>
    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("SHOTS") is { Length: > 0 } folder)
        {
            await page.WaitForTimeoutAsync(600);
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"p-todo-{name}.png") });
        }
    }
}
