namespace AgentFlowCode.E2ETests;

using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>Everything the projects work with is added, shared and kept up on one page (ADR 0055).</summary>
public sealed class ResourceTests(RunningApp app) : BrowserTest(app)
{
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public Task AServer_IsConnectedOnce_Shared_AndUsedByAStage(int width, int height) => this.InBrowserAsync(async page =>
    {
        for (var i = 0; i < 15; i++)
        {
            await this.App.ProjectAsync(); // Enough for the list to scroll.
        }

        var (project, projectName, _) = await this.App.ProjectAsync();
        var name = RunningApp.Unique("Box");
        await OpenAsync(page, "/resources");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        var side = page.Locator(".side");
        await RestAsync(async () => (await BoxAsync(side)).X);
        await LooksRightAsync(page);
        await side.GetByRole(AriaRole.Button, new() { Name = "Server by SSH" }).ClickAsync();
        await page.FillAsync("#connection-name", name);
        await page.FillAsync("#connection-address", $"deploy@{name.ToLowerInvariant().Replace(' ', '-')}");
        await page.SelectOptionAsync("#connection-credential", "none");
        await side.GetByRole(AriaRole.Checkbox, new() { Name = projectName, Exact = true }).CheckAsync();
        await RestAsync(async () => (await BoxAsync(side)).X);
        await LooksRightAsync(page);
        await side.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);

        // A stage of the project finds it, still on this page.
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await page.SelectOptionAsync("#add-project", new SelectOptionValue { Label = projectName });
        await side.GetByRole(AriaRole.Button, new() { Name = "Stage" }).ClickAsync();
        await page.FillAsync("#stage-name", "staging");
        await page.SelectOptionAsync("#stage-reach", "Ssh");
        await Expect(page.Locator("#stage-connection")).ToContainTextAsync(name);
        await page.SelectOptionAsync("#stage-connection", new SelectOptionValue { Label = $"{name} (this project)" });
        await page.FillAsync("#stage-deploy", "make up");
        await side.GetByRole(AriaRole.Button, new() { Name = "Add stage" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);

        var node = page.Locator(".net-node").Filter(new() { HasText = name });
        await Expect(node.Locator(".net-scope")).ToHaveTextAsync(projectName);
        await page.SelectOptionAsync(".net-filter", "all");
        await Expect(node).ToHaveCountAsync(0);
        await page.SelectOptionAsync(".net-filter", project);
        await node.ClickAsync();
        await Expect(side).ToContainTextAsync("staging");
        await side.GetByRole(AriaRole.Button, new() { Name = "Change who" }).ClickAsync();
        var outage = side.Locator("fieldset").Filter(new() { HasText = "It does not answer" }).Locator("input").First;
        await outage.CheckAsync();
        await LooksRightAsync(page);
        await side.Locator(".duties").GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(side.Locator(".duties dd").First).Not.ToContainTextAsync("Nobody named");
        await side.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Expect(page.Locator("#connection-name")).ToHaveValueAsync(name);
        await Expect(side).ToContainTextAsync($"The change reaches {projectName}");
    }, width, height);

    /// <summary>The page asks the repository itself, so a wrong branch shows before a run fails (ADR 0058).</summary>
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public Task ARepository_NamesItself_AndTellsWhetherItsBranchIsThere(int width, int height) => this.InBrowserAsync(async page =>
    {
        var (project, _, _) = await this.App.ProjectAsync();
        var location = this.App.GitRepository("trunk");
        await OpenAsync(page, $"/projects/{project}/settings/repositories");
        await page.GetByRole(AriaRole.Button, new() { Name = "New repository" }).ClickAsync();
        var side = page.Locator(".side");
        await page.SelectOptionAsync("#repo-type", "git");
        await page.FillAsync("#repo-location", location);
        await Expect(page.Locator("#repo-name")).ToHaveValueAsync(location);
        await Expect(page.Locator("#repo-connection")).ToHaveCountAsync(0); // A path needs none.
        await page.FillAsync("#repo-branch", "gone");
        await RestAsync(async () => (await BoxAsync(side)).X);
        await LooksRightAsync(page);
        await side.GetByRole(AriaRole.Button, new() { Name = "Add repository" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);

        var row = page.Locator("tr").Filter(new() { HasText = location });
        await Expect(row.Locator(".conn-dot-failed")).ToBeVisibleAsync();
        await row.GetByRole(AriaRole.Button, new() { Name = "Edit" }).ClickAsync();
        await Expect(page.Locator("#repo-type")).ToHaveValueAsync("git");
        await page.FillAsync("#repo-branch", "trunk");
        await side.GetByRole(AriaRole.Button, new() { Name = "Save repository" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);
        await Expect(row.Locator(".conn-dot-connected")).ToBeVisibleAsync();
    }, width, height);

    [Fact]
    public Task ARepositoryWithoutConnection_LeadsToTheRightForm_AndItsTokenIsNotShownAgain() => this.InBrowserAsync(async page =>
    {
        var (project, _, _) = await this.App.ProjectAsync();
        await OpenAsync(page, $"/projects/{project}/settings/repositories");
        await page.GetByRole(AriaRole.Button, new() { Name = "New repository" }).ClickAsync();
        await page.SelectOptionAsync("#repo-type", "gitlab");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add one" }).ClickAsync();

        var side = page.Locator(".side");
        await Expect(side.Locator("h2")).ToHaveTextAsync("Connect GitLab");
        var name = RunningApp.Unique("Lab");
        await page.FillAsync("#connection-name", name);
        await page.FillAsync("#connection-address", "http://127.0.0.1:9"); // Nobody there: the page says so.
        await page.FillAsync("#connection-token", "very-secret");
        await side.GetByRole(AriaRole.Radio, new() { Name = "All projects, also later ones" }).CheckAsync();
        await side.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);

        var node = page.Locator(".net-node").Filter(new() { HasText = name });
        await Expect(node.Locator(".net-state")).ToHaveTextAsync("error");
        await node.ClickAsync();
        await Expect(side).ToContainTextAsync("It does not answer.");
        await Expect(side).ToContainTextAsync("stored encrypted");
        (await page.ContentAsync()).ShouldNotContain("very-secret");
        await OpenAsync(page, $"/projects/{project}/settings/repositories");
        await page.GetByRole(AriaRole.Button, new() { Name = "New repository" }).ClickAsync();
        await page.SelectOptionAsync("#repo-type", "gitlab");
        await Expect(page.Locator("#repo-connection")).ToContainTextAsync(name);
    });
    /// <summary>A system without a connector: connect it, give it a backlog, and learn where it sends its tickets (ADR 0057).</summary>
    [Fact]
    public Task AnotherSystem_GetsABacklog_ThatSaysWhereToSend() => this.InBrowserAsync(async page =>
    {
        var (project, _, _) = await this.App.ProjectAsync();
        var (desk, backlog) = (RunningApp.Unique("Desk"), RunningApp.Unique("Desk tickets"));
        await OpenAsync(page, "/resources?add=Webhook");
        var side = page.Locator(".side");
        await Expect(side.Locator("h2")).ToHaveTextAsync("Connect Other system");
        await page.FillAsync("#connection-name", desk);
        await page.FillAsync("#connection-token", "very-secret");
        await side.GetByRole(AriaRole.Radio, new() { Name = "All projects, also later ones" }).CheckAsync();
        await side.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);

        await OpenAsync(page, $"/projects/{project}/settings/backlogs");
        await page.GetByRole(AriaRole.Button, new() { Name = "New backlog" }).ClickAsync();
        await page.FillAsync("#backlog-name", backlog);
        await page.SelectOptionAsync("#backlog-type", "webhook");
        await page.SelectOptionAsync("#backlog-connection", new SelectOptionValue { Label = desk });
        await side.GetByRole(AriaRole.Button, new() { Name = "Add backlog" }).ClickAsync();
        await Expect(side).ToHaveCountAsync(0);

        await page.Locator(".backlog-row").Filter(new() { HasText = backlog }).GetByRole(AriaRole.Button, new() { Name = "Edit" }).ClickAsync();
        await Expect(page.Locator("#backlog-inbox")).ToContainTextAsync($"/api/projects/{project}/backlogs/");
    });
}
