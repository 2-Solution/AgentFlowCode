namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>The conversation on the start page and beside every other page; the AI page.</summary>
public sealed class AssistantTests(RunningApp app) : BrowserTest(app)
{
    [Fact]
    public Task Chat_SendsWithEnter_BreaksWithAltEnter_AndPagesOpenBesideIt() => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, "/");
        var input = page.Locator(".talk-compose textarea");
        Task<double> Top() => page.Locator(".talk-compose").EvaluateAsync<double>("e => e.getBoundingClientRect().top");
        var rest = await RestAsync(Top);
        await input.PressSequentiallyAsync("Who reads");
        (await RestAsync(Top)).ShouldBeGreaterThan(rest);
        await input.PressAsync("Alt+Enter");
        await input.PressSequentiallyAsync("the change?");
        (await input.InputValueAsync()).ShouldBe("Who reads\nthe change?");
        await input.PressAsync("Enter");
        await Expect(input).ToHaveValueAsync(string.Empty);
        await Expect(page.GetByText(RunningApp.ModelAnswer).First).ToBeVisibleAsync();

        await OpenAsync(page, "/workflows");
        await Expect(page.Locator(".af-dock")).ToContainTextAsync(RunningApp.ModelAnswer);
        await page.ClickAsync(".af-nav a[title=Resources]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Resources");
        await Expect(page.Locator(".af-dock .talk-compose")).ToBeVisibleAsync();
        Task<bool> ToTheLeft() => page.EvaluateAsync<bool>("() => document.querySelector('.af-dock').getBoundingClientRect().right <= document.querySelector('.af-main').getBoundingClientRect().left + 1");
        (await ToTheLeft()).ShouldBeTrue();
        await LooksRightAsync(page);

        // Without the page there is only the talk, without the talk only the page.
        await page.GetByText("Close page").ClickAsync();
        await Expect(page.Locator(".talk .chat")).ToContainTextAsync(RunningApp.ModelAnswer);
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();
        await page.ClickAsync(".af-nav a[title=Resources]");
        await page.ClickAsync("[data-nav=talk-close]");
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();
        await Expect(page.GetByText("Close page")).ToBeHiddenAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Resources");
        await page.ReloadAsync();
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();

        // A small window has no room for both: the talk covers the page when asked, and the next page is free again.
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await page.SetViewportSizeAsync(1000, 800);
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await Expect(page.Locator(".af-dock .talk-compose")).ToBeVisibleAsync();
        await page.ClickAsync(".af-nav a[title=Workflows]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Workflows");
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();
    });

    /// <summary>Two workflows with the same title once broke the whole page.</summary>
    [Fact]
    public Task Ai_ShowsTheRouting_WhatAnEndpointOffers_AndConnectsAnother() => this.InBrowserAsync(async page =>
    {
        await this.App.WorkflowAsync();
        await this.App.WorkflowAsync();
        await OpenAsync(page, "/ai");
        (await page.Locator(".flow-source", new() { HasText = "AgentFlow default workflow" }).CountAsync()).ShouldBeGreaterThan(1);
        var side = page.Locator(".side");
        await page.Locator(".flow-exec", new() { HasText = "Test model" }).ClickAsync();
        await Expect(side).ToContainTextAsync("Chat");
        await LooksRightAsync(page);
        await page.Keyboard.PressAsync("Escape");

        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await side.GetByText("Inference server").ClickAsync();
        await Expect(side.Locator("input").First).ToBeVisibleAsync();
        await LooksRightAsync(page);
        await page.Keyboard.PressAsync("Escape");

        await page.GetByRole(AriaRole.Button, new() { Name = "MCP access" }).ClickAsync();
        await Expect(page.Locator(".flow-exec").First).ToBeHiddenAsync();
        await LooksRightAsync(page);
    });
}
