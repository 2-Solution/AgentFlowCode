namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>Forms open at the side, only when asked for, and do what they say.</summary>
public sealed class FormTests(RunningApp app) : BrowserTest(app)
{
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public Task Forms_OpenAtTheSide_Readable_AndCloseWithEscape(int width, int height) => this.InBrowserAsync(async page =>
    {
        var (project, _, _) = await this.App.ProjectAsync();
        foreach (var (path, buttons) in new[]
        {
            ("/tasks", new[] { "New task" }),
            ("/projects", ["New project"]),
            ("/workflows", ["New workflow"]),
            ($"/projects/{project}", ["Edit", "New repository", "New stage", "New backlog", "New item"]),
            ("/account", ["Change password", "Add user"]),
        })
        {
            await OpenAsync(page, path);
            await Expect(page.Locator(".side")).ToHaveCountAsync(0);
            foreach (var button in buttons)
            {
                await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).First.ClickAsync();
                var side = page.Locator(".side");
                await Expect(side.Locator("input, select, textarea").First).ToBeVisibleAsync();
                await RestAsync(async () => (await BoxAsync(side)).X);
                await LooksRightAsync(page);
                await page.Keyboard.PressAsync("Escape");
                await Expect(side).ToHaveCountAsync(0);
            }
        }
    }, width, height);

    [Fact]
    public Task FromAnEmptyProject_ToARunningTask() => this.InBrowserAsync(async page =>
    {
        var name = RunningApp.Unique("Bakery");
        await OpenAsync(page, "/projects");
        await page.GetByRole(AriaRole.Button, new() { Name = "New project" }).ClickAsync();
        await page.FillAsync("#proj-name", name);
        await page.ClickAsync(".side .btn-primary");
        await page.WaitForURLAsync("**/projects/*");

        await page.GetByRole(AriaRole.Button, new() { Name = "New item" }).ClickAsync();
        await page.FillAsync("#item-title", "Show opening hours");
        await page.FillAsync("#item-description", "On the first page.");
        await page.ClickAsync(".side button[type=submit]");
        await Expect(page.Locator(".side")).ToHaveCountAsync(0);
        await Expect(page.Locator(".backlog-items-block")).ToContainTextAsync("Show opening hours");

        await page.Locator("#project-workflow").SelectOptionAsync(new SelectOptionValue { Label = "AgentFlow default workflow" });
        await page.GetByRole(AriaRole.Link, new() { Name = "Tasks", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "New task" }).ClickAsync();
        await Expect(page.Locator("#task-project option:checked")).ToHaveTextAsync("(select a project)");
        await page.SelectOptionAsync("#task-project", new SelectOptionValue { Label = name });
        await Expect(page.Locator("#task-backlog option")).ToHaveCountAsync(2);
        await page.SelectOptionAsync("#task-backlog", new SelectOptionValue { Index = 1 });
        await Expect(page.Locator("#task-backlog-item")).ToContainTextAsync("Show opening hours");
    });

    /// <summary>Two people who open a backlog at the same moment both attached a task, and one page broke.</summary>
    [Fact]
    public async Task Backlog_OpenedByManyAtOnce_AnswersEverybody()
    {
        var (project, _, backlog) = await this.App.ProjectAsync();
        var workflow = await this.App.WorkflowAsync();
        await this.App.PostAsync($"projects/{project}/backlogs/{backlog}/mappings", new { itemTypeName = "Story", workflowId = workflow });
        for (var i = 0; i < 5; i++)
        {
            await this.App.PostAsync($"projects/{project}/backlogs/{backlog}/items", new { title = $"Item {i}" });
        }

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => this.App.GetAsync($"projects/{project}/backlogs/{backlog}/items")));
        answers.Select(a => string.Join(',', a.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("taskId").GetString()).Order())).Distinct().ShouldHaveSingleItem();
    }
}
