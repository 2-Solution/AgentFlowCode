namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>The AI speaks up by itself, its rules, what it knows, and devices (issues #44 to #47).</summary>
public sealed class HelpTests(RunningApp app) : BrowserTest(app)
{
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public Task AHint_StandsWhereItBelongs_AndANoWithAReasonGoesIntoTheChat(int width, int height) => this.InBrowserAsync(async page =>
    {
        var (project, name, _) = await this.App.ProjectAsync();
        this.App.HintAbout = name;
        await OpenAsync(page, $"/projects/{project}");
        var hint = page.Locator(".hint-card").Filter(new() { HasText = name });
        for (var i = 0; i < 8 && await hint.CountAsync() == 0; i++)
        {
            await Task.Delay(1500);
            await OpenAsync(page, $"/projects/{project}"); // It looks every half minute by itself.
        }

        await Expect(hint).ToContainTextAsync("no workflow is chosen");
        await LooksRightAsync(page);
        await ShotAsync(page, $"hint-{width}");

        // Elsewhere it is quiet, and on its own page it stands again.
        await hint.GetByRole(AriaRole.Link, new() { Name = "Go there" }).ClickAsync();
        await page.WaitForURLAsync("**/settings/backlogs");
        await Expect(hint).ToBeVisibleAsync();
        await OpenAsync(page, "/workflows");
        await Expect(hint).ToHaveCountAsync(0);

        await OpenAsync(page, $"/projects/{project}/settings/backlogs");
        await hint.GetByRole(AriaRole.Button, new() { Name = "No, because ..." }).ClickAsync();
        await hint.GetByLabel("Why not").FillAsync("tickets are only ideas here");
        await hint.GetByRole(AriaRole.Button, new() { Name = "Say it in the chat" }).ClickAsync();
        await Expect(hint).ToHaveCountAsync(0);
        await Expect(page.GetByText("Said in the chat.")).ToBeVisibleAsync();
    }, width, height);

    [Fact]
    public Task RulesAndFacts_AreSentencesAPersonChanges() => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, "/account/help");
        var rule = page.Locator("[aria-label=Rules] li").Filter(new() { HasText = "When I seem unhappy" });
        await rule.GetByRole(AriaRole.Button, new() { Name = "Change" }).ClickAsync();
        await page.GetByLabel("Rule", new() { Exact = true }).FillAsync("Never comment on my mood.");
        await page.Locator(".fact-form").GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        var changed = page.Locator("[aria-label=Rules] li").Filter(new() { HasText = "Never comment on my mood." });
        await Expect(changed).ToContainTextAsync("Before: \"When I seem unhappy");
        await LooksRightAsync(page);
        await ShotAsync(page, "rules");
        await changed.GetByRole(AriaRole.Button, new() { Name = "Take back" }).ClickAsync();
        await Expect(page.Locator("[aria-label=Rules] li p").Filter(new() { HasText = "When I seem unhappy" }).First).ToBeVisibleAsync();

        var (project, _, _) = await this.App.ProjectAsync();
        await OpenAsync(page, $"/projects/{project}/settings/facts");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a fact" }).ClickAsync();
        await page.GetByLabel("New fact").FillAsync("The tests need a database.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await Expect(page.Locator(".fact-list")).ToContainTextAsync("Written by hand");
        await LooksRightAsync(page);
        await ShotAsync(page, "facts");
        await page.Locator(".fact-list").GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await Expect(page.GetByText("Nothing is recorded yet.")).ToBeVisibleAsync();
    });

    [Fact]
    public Task ADevice_IsWrittenDown_AndAStageRunsOnIt() => this.InBrowserAsync(async page =>
    {
        var name = RunningApp.Unique("Nook");
        await OpenAsync(page, "/resources");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await page.Locator(".side").GetByRole(AriaRole.Button, new() { Name = "Device" }).ClickAsync();
        await page.FillAsync("#device-name", name);
        await page.FillAsync("#device-address", $"https://{name.Replace(' ', '-').ToLowerInvariant()}.example.org");
        await page.FillAsync("#device-access", "By ssh from the office");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add device" }).ClickAsync();
        await Expect(page.Locator(".side")).ToHaveCountAsync(0);
        await page.Locator(".net-node").Filter(new() { HasText = name }).ClickAsync();
        await Expect(page.Locator("#device-access")).ToHaveValueAsync("By ssh from the office");
        await LooksRightAsync(page);
        await ShotAsync(page, "device");

        var (project, _, _) = await this.App.ProjectAsync();
        await OpenAsync(page, $"/projects/{project}/settings/stages");
        await page.GetByRole(AriaRole.Button, new() { Name = "New stage" }).First.ClickAsync();
        await page.FillAsync("#stage-name", "Try out");
        await page.SelectOptionAsync("#stage-device", new SelectOptionValue { Label = name });
        await page.FillAsync("#stage-address", "/shop");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add stage" }).ClickAsync();
        await Expect(page.Locator(".side")).ToHaveCountAsync(0);
        await Expect(page.Locator($"a[href='https://{name.Replace(' ', '-').ToLowerInvariant()}.example.org/shop']").First).ToBeVisibleAsync();
    });

    /// <summary>Pictures for a person who wants to look at it: SHOTS names the folder.</summary>
    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("SHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"h-{name}.png") });
        }
    }
}
