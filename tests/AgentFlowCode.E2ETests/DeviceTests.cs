namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>Devices people write down (issue #47).</summary>
public sealed class DeviceTests(RunningApp app) : BrowserTest(app)
{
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
