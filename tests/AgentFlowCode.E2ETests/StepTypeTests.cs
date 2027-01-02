namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>A step type of one's own, from the form into a workflow (issue #90).</summary>
public sealed class StepTypeTests(RunningApp app) : BrowserTest(app)
{
    [Fact]
    public Task AStepType_IsMade_AndUsedInAWorkflow() => this.InBrowserAsync(async page =>
    {
        var title = RunningApp.Unique("Lines");
        await OpenAsync(page, "/step-types/new");
        await page.GetByLabel("Name", new() { Exact = true }).First.FillAsync(title);
        await page.GetByLabel("Script", new() { Exact = true }).FillAsync("echo \"count=3\" > \"$STEP_RESULTS\"");
        await page.GetByRole(AriaRole.Button, new() { Name = "Choose the icon" }).ClickAsync();
        await page.GetByLabel("SVG file").SetInputFilesAsync(new FilePayload { Name = "i.svg", MimeType = "image/svg+xml", Buffer = "<svg><path d='M3 9h12'/></svg>"u8.ToArray() });
        await Expect(page.Locator(".step-edit-name path")).ToHaveAttributeAsync("d", "M3 9h12");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add an input" }).ClickAsync();
        await page.Locator(".step-fields").First.GetByLabel("Name", new() { Exact = true }).FillAsync("word");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a result" }).ClickAsync();
        await Expect(page.Locator(".step-fields")).ToHaveCountAsync(2);
        await page.Locator(".step-fields").Last.GetByLabel("Name", new() { Exact = true }).FillAsync("count");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        await Expect(page.GetByText("Saved as version 1.")).ToBeVisibleAsync();
        page.Url.ShouldNotEndWith("/new");

        // It is offered in the designer, and its form has the fields of the type.
        var workflow = await this.App.WorkflowAsync();
        await OpenAsync(page, $"/workflows/{workflow}");
        await page.Locator(".canvas-node").First.WaitForAsync();
        await page.Locator(".step-palette button").Filter(new() { HasText = title }).ClickAsync();
        await Expect(page.Locator(".canvas-node.is-selected .canvas-node-title")).ToHaveTextAsync(title);
        await Expect(page.Locator(".canvas-node.is-selected .canvas-node-title path")).ToHaveAttributeAsync("d", "M3 9h12");
        await Expect(page.Locator(".canvas-toolbar .hint").First).Not.ToContainTextAsync("at the start");
        await page.Locator("#own-word").FillAsync("todo");
        await page.Locator("#own-word").BlurAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(page.Locator(".validation-ok")).ToBeVisibleAsync();
        (await this.App.GetAsync($"workflows/{workflow}")).GetProperty("yaml").GetString()!.ShouldContain("word: todo");

        await OpenAsync(page, "/step-types");
        await Expect(page.Locator(".step-type").Filter(new() { HasText = title })).ToContainTextAsync("in 1 workflow");
    }, 1700, 950);
}
