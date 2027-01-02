namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>The backlog as a list and as a board, while somebody else and the runs change it (issue #74, #78, #80).</summary>
public sealed class BacklogTests(RunningApp app) : BrowserTest(app)
{
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public Task Items_FoldOpenAndLinkToEachOther(int width, int height) => this.InBrowserAsync(async page =>
    {
        var (project, _, backlog) = await this.App.ProjectAsync();
        var items = $"projects/{project}/backlogs/{backlog}/items";
        var whole = await IdAsync(items, new { title = "Checkout", itemTypeName = "Epic", description = "Four of ten people leave here." });
        var part = await IdAsync(items, new { title = "Order without an account, with the address asked for only once", parentId = whole });

        await OpenAsync(page, $"/projects/{project}/backlog");
        await Expect(page.Locator(".item-row")).ToHaveCountAsync(2);
        await LooksRightAsync(page);
        await page.ClickAsync("button.item-fold");
        await Expect(page.Locator(".item-row")).ToHaveCountAsync(1);

        await page.GetByRole(AriaRole.Link, new() { Name = "Checkout", Exact = true }).ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Checkout");
        await Expect(page.Locator(".item-text")).ToContainTextAsync("Four of ten");
        await LooksRightAsync(page);
        await page.GetByRole(AriaRole.Link, new() { Name = "Order without" }).ClickAsync();
        await Expect(page.Locator("h1")).ToContainTextAsync("Order without");
        page.Url.ShouldEndWith(part);
        await page.GetByRole(AriaRole.Link, new() { Name = "Back to the backlog" }).ClickAsync();
        await Expect(page.Locator(".item-row")).ToHaveCountAsync(2);
    }, width, height);

    /// <summary>A run takes the ticket along; nobody reloads the page.</summary>
    [Fact]
    public Task ACard_GlidesWhenItsRunStarts_AndCanBeDragged() => this.InBrowserAsync(async page =>
    {
        var workflow = await this.App.WorkflowAsync();
        var (project, _, backlog) = await this.App.ProjectAsync();
        await this.App.PostAsync($"projects/{project}/backlogs/{backlog}/mappings", new { itemTypeName = "Story", workflowId = workflow });
        var items = $"projects/{project}/backlogs/{backlog}/items";
        var id = await IdAsync(items, new { title = "Cart loses items" });
        await IdAsync(items, new { title = "Opening hours" });
        await OpenAsync(page, $"/projects/{project}/backlog?view=board");
        ILocator Lane(string name) => page.Locator($".board-lane[aria-label='{name}']");
        await Expect(Lane("To do").Locator(".board-card")).ToHaveCountAsync(2);

        // Every movement is written down, since it is over soon.
        await page.EvaluateAsync("""
            () => { const o = Element.prototype.animate; window.moved = []; Element.prototype.animate = function (k, t) { if (this.dataset?.live) { window.moved.push(this.dataset.live); } return o.call(this, k, t); }; }
            """);
        var task = (await this.App.GetAsync($"{items}/kept")).EnumerateArray().Single(i => i.GetProperty("id").GetString() == id).GetProperty("taskId").GetString(); // Made by the rules of the project.
        await this.App.PostAsync($"tasks/{task}/runs", new { });
        await Expect(Lane("In progress").Locator(".board-card")).ToContainTextAsync("Cart loses items");
        (await page.EvaluateAsync<string[]>("() => window.moved")).ShouldContain(id);
        await LooksRightAsync(page);

        await Lane("To do").Locator(".board-card").DragToAsync(Lane("Done"));
        await Expect(Lane("Done").Locator(".board-card")).ToContainTextAsync("Opening hours");
        (await this.App.GetAsync($"{items}/kept")).EnumerateArray().Single(i => i.GetProperty("id").GetString() != id).GetProperty("state").GetString().ShouldBe("Done");
    });

    [Fact]
    public Task ALongList_LoadsWhileItScrolls_UnderAHeaderThatStays() => this.InBrowserAsync(async page =>
    {
        var (project, _, backlog) = await this.App.ProjectAsync();
        await Task.WhenAll(Enumerable.Range(1, 120).Chunk(30).Select(async part =>
        {
            foreach (var n in part)
            {
                await this.App.PostAsync($"projects/{project}/backlogs/{backlog}/items", new { title = $"Thing {n}" });
            }
        }));
        await OpenAsync(page, $"/projects/{project}/backlog");
        await Expect(page.Locator(".item-row")).ToHaveCountAsync(50);
        for (var left = 20; left > 0 && await page.Locator(".item-row").CountAsync() < 120; left--)
        {
            await page.Mouse.MoveAsync(700, 500);
            await page.Mouse.WheelAsync(0, 3000);
            await Task.Delay(200);
        }

        await Expect(page.Locator(".item-row")).ToHaveCountAsync(120);
        await Expect(page.Locator(".more-rows")).ToHaveCountAsync(0);
        (await BoxAsync(page.Locator(".page-head"))).Y.ShouldBe(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "New item" }).ClickAsync(); // Still in reach.
        await Expect(page.Locator("#item-title")).ToBeVisibleAsync();
    });

    private async Task<string> IdAsync(string path, object item) => (await this.App.PostAsync(path, item)).GetProperty("id").GetString()!;
}
