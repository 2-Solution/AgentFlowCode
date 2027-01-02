namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>A run of the default workflow, watched and decided in the browser.</summary>
public sealed class RunTests(RunningApp app) : BrowserTest(app)
{
    [Fact]
    public Task Run_AsksThePerson_LoopsOnFindings_AndEndsDone() => this.InBrowserAsync(async page =>
    {
        ILocator Node(string id, string state) => page.Locator($"[data-node={id}].{state}");
        var patient = new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 };
        var (task, _) = await this.App.RunAsync();
        await OpenAsync(page, $"/tasks/{task}");

        // The architect asks; a number key answers.
        await Expect(page.Locator(".question-dialog")).ToBeVisibleAsync(patient);
        await LooksRightAsync(page);
        await page.Keyboard.PressAsync("1");

        // The plan goes back once with a typed answer, and comes again without a second question.
        await Expect(Node("requirements-approval", "WAITING_FOR_APPROVAL")).ToBeVisibleAsync(patient);
        await page.GetByText("Request changes…").ClickAsync();
        await page.Locator(".question-dialog textarea").FillAsync("Cover refunds too");
        await page.Keyboard.PressAsync("Enter");
        // Waits for the second round, not for a state that may be over before anyone looks.
        await Expect(Node("requirements-approval", "WAITING_FOR_APPROVAL").Filter(new() { HasText = "iter 2" })).ToBeVisibleAsync(patient);
        await Node("requirements-approval", "WAITING_FOR_APPROVAL").Locator("button.success").ClickAsync();

        // The first review finds something, so the implementer works twice.
        await Expect(Node("consolidate", "COMPLETED")).ToBeVisibleAsync(patient);
        await Expect(page.Locator("[data-node=implementer]").Filter(new() { HasText = "iter 2" })).ToBeVisibleAsync(patient);

        // The same run as a table, live, decided there; the page does not scroll, and the choice is kept.
        await page.GetByRole(AriaRole.Button, new() { Name = "Table", Exact = true }).ClickAsync();
        var last = page.Locator("[data-step=ready-for-pr]");
        await Expect(last.Locator(".step-decide .success")).ToBeVisibleAsync(patient);
        await Expect(page.Locator("[data-step=implementer] .round")).ToHaveTextAsync("2");
        await page.Locator("[data-step=implementer] .step-open").ClickAsync();
        await Expect(page.Locator(".step-activity h4").First).ToHaveTextAsync("Round 2");
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollHeight - innerHeight")).ShouldBeLessThanOrEqualTo(0, "the page scrolls");
        await LooksRightAsync(page);
        await page.ReloadAsync();
        await last.Locator(".step-decide .success").ClickAsync();
        await Expect(page.Locator(".status-pill.done")).ToBeVisibleAsync(patient);

        await OpenAsync(page, "/tasks");
        await LooksRightAsync(page);
    }, 1600, 1000);

    [Fact]
    public Task MovedCard_IsKept_SharedWithTheDesigner_AndAutoLayoutForgetsIt() => this.InBrowserAsync(async page =>
    {
        var (task, workflow) = await this.App.RunAsync();
        async Task<bool> Moved() => (await this.App.GetAsync($"workflows/{workflow}")).GetProperty("layout") is { ValueKind: System.Text.Json.JsonValueKind.Object } l && l.EnumerateObject().Any();
        async Task Becomes(bool moved)
        {
            for (var left = 50; await Moved() != moved; left--)
            {
                left.ShouldBeGreaterThan(0, $"moved should be {moved}");
                await Task.Delay(100);
            }
        }

        await OpenAsync(page, $"/tasks/{task}");
        await page.Locator(".question-dialog").WaitForAsync();
        await page.Keyboard.PressAsync("1");
        await page.Locator("[data-node=requirements-approval].WAITING_FOR_APPROVAL").WaitForAsync(new() { Timeout = 30_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Fit all" }).ClickAsync();
        await RestAsync(() => ZoomAsync(page));
        (await Moved()).ShouldBeFalse();
        var card = page.Locator("[data-node=orchestrator]");
        var before = await BoxAsync(card);
        await DragAsync(page, before.X + (before.Width * .45f), before.Y + 6, before.X + (before.Width * .45f) + 20, before.Y + 96);
        ((await BoxAsync(card)).Y - before.Y).ShouldBe(90, 4);
        await Becomes(true);

        await OpenAsync(page, $"/workflows/{workflow}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Auto layout" }).ClickAsync();
        await Becomes(false);
    }, 1600, 1000);
}
