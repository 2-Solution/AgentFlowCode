namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>The workflow designer with mouse, touchpad and keyboard.</summary>
public sealed class DesignerTests(RunningApp app) : BrowserTest(app)
{
    private Task DesignAsync(Func<IPage, Task> steps, [System.Runtime.CompilerServices.CallerMemberName] string name = "") => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, $"/workflows/{await this.App.WorkflowAsync()}");
        await page.Locator(".canvas-node").First.WaitForAsync();
        await RestAsync(() => ZoomAsync(page));
        await steps(page);
    }, 1700, 950, name: name);

    private static ILocator Card(IPage page, string title) =>
        page.Locator(".canvas-node").Filter(new() { Has = page.Locator($".canvas-node-title:text-is(\"{title}\")") });

    private static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    /// <summary>The canvas has fields of the same names, which go with it.</summary>
    private static async Task ShowFormsAsync(IPage page)
    {
        await Button(page, "Table").ClickAsync();
        await Expect(Button(page, "Table")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    private static async Task ShowAllAsync(IPage page)
    {
        await Button(page, "Show the whole workflow").ClickAsync();
        await RestAsync(() => ZoomAsync(page));
    }

    /// <summary>Half a window, a phone, and a window with a zoomed page (issue #132).</summary>
    [Theory]
    [InlineData(1000, 700)]
    [InlineData(390, 844)]
    public Task Chart_IsThere_InANarrowWindow(int width, int height) => this.InBrowserAsync(async page =>
    {
        await OpenAsync(page, $"/workflows/{await this.App.WorkflowAsync()}");
        var card = page.Locator(".canvas-node").First;
        await card.ScrollIntoViewIfNeededAsync();
        await RestAsync(() => ZoomAsync(page));
        (await BoxAsync(page.Locator(".flow-viewport").First)).Height.ShouldBeGreaterThan(300);
        await ShotAsync(page, $"narrow-{width}");
        await card.ClickAsync();
        await Expect(page.Locator(".canvas-node.is-selected")).ToHaveCountAsync(1);
        var from = await BoxAsync(card);
        await DragAsync(page, from.X + 30, from.Y + 12, from.X + 60, from.Y + 32);
        for (var left = 40; Math.Abs((await BoxAsync(card)).X - from.X - 30) > 3; left--)
        {
            left.ShouldBeGreaterThan(0, "the card did not move");
            await Task.Delay(50);
        }

        await LooksRightAsync(page);
    }, width, height);

    [Fact]
    public Task Zoom_WithTwoFingers_ZoomsTheCanvas_AndNotThePage() => this.DesignAsync(async page =>
    {
        var touchpad = await page.Context.NewCDPSessionAsync(page);
        var view = await BoxAsync(page.Locator(".flow-viewport").First);
        async Task<double> Pinch(int delta)
        {
            for (var i = 0; i < 20; i++)
            {
                await touchpad.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object>
                {
                    ["type"] = "mouseWheel", ["x"] = view.X + (view.Width / 2), ["y"] = view.Y + (view.Height / 2), ["deltaX"] = 0, ["deltaY"] = delta, ["modifiers"] = 2,
                });
            }

            return await RestAsync(() => ZoomAsync(page));
        }

        var start = await ZoomAsync(page);
        var near = await Pinch(-3);
        near.ShouldBeGreaterThan(start * 1.1);
        (await Pinch(3)).ShouldBeLessThan(near * 0.9);
        (await page.EvaluateAsync<double>("() => visualViewport.scale")).ShouldBe(1);
    });

    [Fact]
    public Task Zoom_WithPlusAndMinus_Glides_AndStandardIsAlwaysTheSame() => this.DesignAsync(async page =>
    {
        var start = await ZoomAsync(page);
        await page.EvaluateAsync(
            """
            () => { window.seen = new Set(); const e = document.querySelector('.diagram-html-layer');
              const look = () => { seen.add(new DOMMatrix(getComputedStyle(e).transform).a.toFixed(3)); requestAnimationFrame(look); }; look(); }
            """);
        await Button(page, "Zoom in").ClickAsync();
        (await RestAsync(() => ZoomAsync(page))).ShouldBeGreaterThan(start * 1.1);
        (await page.EvaluateAsync<int>("() => seen.size")).ShouldBeGreaterThan(2, "the zoom jumped"); // Start, end, and at least one in between; slow computers draw few.
        await ShowAllAsync(page);
        await Button(page, "Standard zoom").ClickAsync();
        (await RestAsync(() => ZoomAsync(page))).ShouldBe(start, 0.01);
    });

    [Fact]
    public Task Steps_AreSelectedByClick_ByKey_AndWithAFrame() => this.DesignAsync(async page =>
    {
        await ShowAllAsync(page);
        var selected = page.Locator(".canvas-node.is-selected");
        await Card(page, "Implementer").ClickAsync();
        await Expect(selected).ToHaveCountAsync(1);
        await Card(page, "Orchestrator").ClickAsync(new() { Modifiers = [KeyboardModifier.Control] });
        await Expect(selected).ToHaveCountAsync(2);
        await Card(page, "Orchestrator").ClickAsync(new() { Modifiers = [KeyboardModifier.Control] });
        await Expect(selected).ToHaveCountAsync(1);

        var small = await ZoomAsync(page);
        await Button(page, "Zoom to selection").ClickAsync();
        (await RestAsync(() => ZoomAsync(page))).ShouldBeGreaterThan(small);

        await ShowAllAsync(page);
        var view = await BoxAsync(page.Locator(".flow-viewport").First);
        await page.Keyboard.DownAsync("Shift");
        await DragAsync(page, view.X + 4, view.Y + 4, view.X + view.Width - 4, view.Y + view.Height - 4);
        await page.Keyboard.UpAsync("Shift");
        await Expect(selected).ToHaveCountAsync(await page.Locator(".canvas-node").CountAsync());
    });

    [Fact]
    public Task Step_IsAdded_ByClickAndByDragging_WithANameOfItsOwn() => this.DesignAsync(async page =>
    {
        await ShowAllAsync(page);
        var cards = page.Locator(".canvas-node");
        var count = await cards.CountAsync();
        await Card(page, "Implementer").ClickAsync();
        var checks = page.Locator(".step-palette").GetByRole(AriaRole.Button, new() { Name = "Approval" }).First;
        await checks.ClickAsync();
        await Expect(cards).ToHaveCountAsync(count + 1);

        var from = await BoxAsync(checks);
        var to = await BoxAsync(Card(page, "Orchestrator"));
        await DragAsync(page, from.X + 20, from.Y + 10, to.X + (to.Width / 2), to.Y + (to.Height / 2));
        await Expect(cards).ToHaveCountAsync(count + 2);

        await ShowFormsAsync(page);
        var names = page.Locator("tr.is-clickable td:first-child");
        await Expect(names.First).ToBeVisibleAsync();
        (await names.AllInnerTextsAsync()).ShouldBeUnique();
    });

    [Fact]
    public Task StepAndConnection_AreRemoved_AndUndoBringsThemBack() => this.DesignAsync(async page =>
    {
        await ShowAllAsync(page);
        var review = page.Locator(".canvas-node.code-review");
        await review.HoverAsync();
        await review.Locator(".canvas-node-remove").ClickAsync();
        await Expect(review).ToHaveCountAsync(0);
        await page.Locator(".canvas-surface").FocusAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Expect(review).ToHaveCountAsync(1);
        await ShowAllAsync(page);

        var edges = page.Locator(".is-choosable");
        var count = await edges.CountAsync();
        var middle = await page.EvaluateAsync<float[]>(
            """
            () => { const path = document.querySelector('.is-choosable path'), at = path.getPointAtLength(path.getTotalLength() / 2), m = path.getScreenCTM();
              return [at.x * m.a + m.e, at.y * m.d + m.f]; }
            """);
        await page.Mouse.ClickAsync(middle[0], middle[1]);
        await Expect(page.Locator("button:has-text(\"Remove connection\")")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Delete");
        await Expect(edges).Not.ToHaveCountAsync(count);
        await Button(page, "Undo").ClickAsync();
        await Expect(edges).ToHaveCountAsync(count);
    });

    [Fact]
    public Task History_ShowsTheChange_AndRestoresAnOlderState() => this.DesignAsync(async page =>
    {
        await ShowFormsAsync(page);
        await page.FillAsync("#spec-title", "Renamed by a test");
        await page.Keyboard.PressAsync("Tab");
        await page.Locator(".wf-actions").GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(page.Locator(".validation-ok")).ToBeVisibleAsync();

        await Button(page, "History").ClickAsync();
        var entries = page.Locator(".history-entry");
        await Expect(entries).ToHaveCountAsync(2);
        await Expect(page.Locator(".is-added").First).ToContainTextAsync("Renamed by a test");
        await entries.Nth(1).ClickAsync();
        await page.Locator("button:has-text(\"Restore revision 1\")").ClickAsync();
        await Expect(entries).ToHaveCountAsync(3);
    });
}
