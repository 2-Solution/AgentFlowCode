namespace AgentFlowCode.E2ETests;

using System.Text.Json;
using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>A process from its template to a ticket that goes through it, and recurring work (issues #54 and #69).</summary>
public sealed class ProcessTests(RunningApp app) : BrowserTest(app)
{
    [Fact]
    public Task ATicket_GoesThroughAProcess_ThatWasMadeFromATemplate() => this.InBrowserAsync(async page =>
    {
        var title = RunningApp.Unique("Our way");
        await OpenAsync(page, "/processes");
        await page.Locator(".process-card.is-template").Filter(new() { HasText = "Specification first" }).ClickAsync();
        await page.WaitForURLAsync("**/processes/new?from=*");
        // The form is not there before the page reacts: what is typed then would be lost.
        (await (await page.APIRequest.GetAsync(page.Url)).TextAsync()).ShouldNotContain("process-title");
        await page.Locator("#process-title").FillAsync(title);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        await Expect(page.GetByText("Saved.", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(page.Locator(".process-state")).ToHaveCountAsync(6);
        await LooksRightAsync(page);

        // The backlog chooses it in its form.
        var (project, _, backlog) = await this.App.ProjectAsync();
        await OpenAsync(page, $"/projects/{project}/settings/backlogs");
        await page.Locator(".backlog-row").First.GetByRole(AriaRole.Button, new() { Name = "Edit" }).ClickAsync();
        await page.Locator("#backlog-process").SelectOptionAsync(new SelectOptionValue { Label = title });
        await page.GetByRole(AriaRole.Button, new() { Name = "Save backlog" }).ClickAsync();
        await Expect(page.Locator(".side")).ToHaveCountAsync(0);

        // Its ticket says what is missing, and goes on when a person says so.
        var vague = (await this.App.PostAsync($"projects/{project}/backlogs/{backlog}/items", new { title = "Vague wish" })).GetProperty("id").GetString();
        await OpenAsync(page, $"/projects/{project}/backlog/{vague}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Move to Specify" }).ClickAsync();
        await Expect(page.Locator(".phase-move").Filter(new() { HasText = "Move to Agreed" })).ToContainTextAsync("The ticket has no description.");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Move to Agreed" })).ToBeDisabledAsync();

        await OpenAsync(page, $"/projects/{project}/backlog?view=board");
        await Expect(page.Locator(".board-lane")).ToHaveCountAsync(6);
        await Expect(page.Locator(".board-lane").Nth(1)).ToContainTextAsync("Vague wish");

        await OpenAsync(page, $"/projects/{project}/process");
        await Expect(page.Locator(".process-ticket")).ToContainTextAsync("Vague wish");
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan", Exact = true }).ClickAsync();
        await Expect(page.Locator(".process-state").Nth(1)).ToContainTextAsync("Specify");
        await LooksRightAsync(page);
    }, 1500, 950);

    [Fact]
    public Task RecurringWork_IsSetUpFromATemplate() => this.InBrowserAsync(async page =>
    {
        var (project, _, _) = await this.App.ProjectAsync();
        var workflow = await this.App.WorkflowAsync();
        await OpenAsync(page, $"/projects/{project}/settings/recurring");
        await page.GetByRole(AriaRole.Button, new() { Name = "Review the security" }).ClickAsync();
        await page.Locator("#check-days").FillAsync("14");
        await page.Locator("#recurring-workflow").SelectOptionAsync(workflow);
        await page.Locator(".side").GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(page.Locator(".recurring-head")).ToContainTextAsync("Next on Mon");
        await Expect(page.Locator(".recurring-head")).ToContainTextAsync("“Did the code change?”");
        await LooksRightAsync(page);

        var work = (await this.App.GetAsync($"projects/{project}/recurring")).GetProperty("work").EnumerateArray().Single();
        work.GetProperty("checkWith").GetProperty("days").GetString().ShouldBe("14");
    });
}
