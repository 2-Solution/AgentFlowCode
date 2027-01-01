namespace AgentFlowCode.E2ETests;

using System.Net.Http.Json;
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
        (await this.App.Api.DeleteAsync("assistant")).EnsureSuccessStatusCode(); // Another test may have talked before.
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

        // Who goes straight to a page sees the page alone, and cannot close it: nothing would be left.
        var dock = page.Locator(".af-dock");
        await SettingsAsync(page, "Workflows");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Workflows");
        await Expect(dock).ToBeHiddenAsync();
        await Expect(page.GetByText("Close page")).ToBeHiddenAsync();

        // The talk comes in at the left, and stays there when the page is loaded again.
        Task StillAsync() => page.WaitForFunctionAsync("() => !document.querySelector('.af-shell').hasAttribute('data-moving')");
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await Expect(dock).ToContainTextAsync(RunningApp.ModelAnswer);
        await StillAsync();
        (await page.EvaluateAsync<bool>("() => document.querySelector('.af-dock').getBoundingClientRect().right <= document.querySelector('.af-main').getBoundingClientRect().left + 1")).ShouldBeTrue();
        await LooksRightAsync(page);
        await page.ReloadAsync();
        await Expect(dock.Locator(".talk-compose")).ToBeVisibleAsync();

        // Without the page there is only the talk. Back on a page by the menu, it is alone again.
        await page.GetByText("Close page").ClickAsync();
        await Expect(page.Locator(".talk .chat")).ToContainTextAsync(RunningApp.ModelAnswer);
        await Expect(dock).ToBeHiddenAsync();
        await SettingsAsync(page, "Resources");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Resources");
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await page.ClickAsync("[data-nav=talk-close]");
        await Expect(dock).ToBeHiddenAsync();
        await StillAsync();

        // A small window has no room for both: the talk covers the page when asked, and the next page is free again.
        await page.SetViewportSizeAsync(1000, 800);
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await Expect(dock.Locator(".talk-compose")).ToBeVisibleAsync();
        await SettingsAsync(page, "Workflows");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Workflows");
        await Expect(dock).ToBeHiddenAsync();
    });

    /// <summary>The talk was gone for a moment when a page was closed, and a page of the menu flew in from the edge (issue #70).</summary>
    [Fact]
    public Task Chat_StaysInSightWhenAPageCloses_AndPagesOfTheMenuStandStill() => this.InBrowserAsync(async page =>
    {
        // Looks at every frame: the widest way of the page, and how little of the talk was ever to be seen.
        const string Watch = """
            () => {
                const seen = window.seen = { right: 0, least: 1, moved: false };
                const look = () => {
                    const main = document.querySelector('.af-main'), dock = document.querySelector('.af-dock');
                    seen.right = Math.max(seen.right, main.getBoundingClientRect().left);
                    const beside = dock.getBoundingClientRect().width > 0 ? +getComputedStyle(dock).opacity : 0;
                    const middle = document.querySelector('.talk') ? +getComputedStyle(main).opacity : 0;
                    seen.least = Math.min(seen.least, beside + middle);
                    seen.moved ||= dock.getBoundingClientRect().left > 300;
                    requestAnimationFrame(look);
                };
                look();
            }
            """;
        await OpenAsync(page, "/");
        await page.EvaluateAsync(Watch);
        await SettingsAsync(page, "Resources");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Resources");
        await page.WaitForTimeoutAsync(600);
        (await page.EvaluateAsync<double>("() => seen.right")).ShouldBeLessThanOrEqualTo(241);

        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await Expect(page.Locator(".af-dock .talk-compose")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(600);
        await page.EvaluateAsync(Watch);
        await page.GetByText("Close page").ClickAsync();
        await Expect(page.Locator(".af-dock")).ToBeHiddenAsync();
        (await page.EvaluateAsync<double>("() => seen.least")).ShouldBeGreaterThan(.6);
        (await page.EvaluateAsync<bool>("() => seen.moved")).ShouldBeTrue();
    });

    /// <summary>Coming from another page a long talk stood at its very top (issue #95).</summary>
    [Fact]
    public Task Chat_OpensAtItsEnd_AndLeavesWhoReadsFurtherUp() => this.InBrowserAsync(async page =>
    {
        await this.App.ProjectAsync(); // Brings the dashboard into the menu.
        (await this.App.Api.DeleteAsync("assistant")).EnsureSuccessStatusCode();
        await OpenAsync(page, "/");
        async Task SayAsync(string text)
        {
            var answers = await page.Locator(".chat-line.is-ai").CountAsync();
            await page.FillAsync(".talk-compose textarea", text);
            await page.PressAsync(".talk-compose textarea", "Enter");
            await Expect(page.Locator(".chat-line.is-ai")).ToHaveCountAsync(answers + 1);
        }

        await SayAsync("The first one");
        await SayAsync(string.Concat(Enumerable.Repeat("A long text that fills the window. ", 200)));
        const string Away = "([box]) => { const e = box ? document.querySelector(box) : document.scrollingElement; return e.scrollHeight - e.clientHeight - e.scrollTop; }";
        async Task AtTheEndAsync(string? box)
        {
            await page.WaitForTimeoutAsync(1700); // Also after everything that moves and loads.
            (await page.EvaluateAsync<double>(Away, new[] { box })).ShouldBeLessThan(3);
        }

        // By the logo, by the back button, by loading it again.
        await page.ClickAsync(".af-sidebar a[href*=dashboard]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Dashboard");
        await page.ClickAsync(".af-sidebar .af-brand");
        await AtTheEndAsync(null);
        await page.ClickAsync(".af-sidebar a[href*=dashboard]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Dashboard");
        await page.GoBackAsync();
        await AtTheEndAsync(null);
        await page.ReloadAsync();
        await AtTheEndAsync(null);

        // What comes in from elsewhere leaves the place where somebody reads, and says that it is there.
        await page.Mouse.MoveAsync(700, 300);
        await page.Mouse.WheelAsync(0, -5000);
        await page.WaitForFunctionAsync("() => scrollY === 0");
        (await this.App.Api.PostAsJsonAsync("assistant/messages", new { text = "From another window" })).EnsureSuccessStatusCode();
        await page.GetByRole(AriaRole.Button, new() { Name = "New message" }).ClickAsync(new() { Timeout = 20_000 });
        await AtTheEndAsync(null);

        // Beside a page it has a scroll bar of its own.
        await page.ClickAsync(".af-sidebar a[href*=dashboard]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Dashboard");
        await page.ClickAsync(".af-sidebar [data-nav=talk]");
        await Expect(page.Locator(".af-dock .chat-line").First).ToBeVisibleAsync();
        await AtTheEndAsync(".af-dock .chat-lines");
    });

    /// <summary>On the start page the talk brings in the page it speaks of, beside itself (issue #68).</summary>
    [Fact]
    public Task Chat_BringsInThePageItTalksAbout() => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, "/");
        await page.FillAsync(".talk-compose textarea", RunningApp.ShowWish);
        await page.PressAsync(".talk-compose textarea", "Enter");
        await page.WaitForURLAsync("**/resources");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Resources");
        await Expect(page.Locator(".af-dock")).ToContainTextAsync(RunningApp.ShowWish);
        await Expect(page.Locator(".af-dock .chat-part")).ToContainTextAsync("Resources"); // Named, not shown twice (issue #101).
        await Expect(page.Locator(".af-dock .part-live")).ToHaveCountAsync(0);
        await Expect(page.GetByText("Close page")).ToBeVisibleAsync();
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
