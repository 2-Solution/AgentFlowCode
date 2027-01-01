namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>
/// Regression tests for the issue #7 UX changes on the project page:
/// create forms open only on click, settings stay editable, a connected
/// backlog lists its items without extra clicks and every connection row
/// carries a state dot.
/// </summary>
public sealed class ProjectPagesTests : IDisposable
{
    private const string ProjectId = "00000000-0000-0000-0000-000000000003";
    private const string RepositoryId = "00000000-0000-0000-0000-000000000004";
    private const string Whole = "00000000-0000-0000-0000-000000000009";
    private const string Part = "00000000-0000-0000-0000-00000000000a";
    private const string BacklogId = "00000000-0000-0000-0000-000000000005";

    private readonly RecordingHttpHandler handler = new();

    private BunitContext ContextWith(BunitContext context)
    {
        context.JSInterop.Mode = JSRuntimeMode.Loose; // The glide of what changed is for the browser.
        context.Services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        context.Services.AddSingleton(new ApiClient(
            new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));
        return context;
    }

    private void SetupProject(string sourceType = "Local", string? projectKey = null, string? location = "/tmp/repo")
    {
        this.handler.Responses["api/workflows"] = "[]";
        this.handler.Responses[$"api/projects/{ProjectId}"] =
            $$"""
            {
                "id": "{{ProjectId}}",
                "name": "Demo project",
                "description": "desc",
                "autoCreateTasks": true,
                "requiredItemState": "Open",
                "startMode": "Manual",
                "createdAt": "2027-01-01T10:00:00Z",
                "repositories": [
                    {"id": "{{RepositoryId}}", "name": "Demo repository", "sourceType": "LocalGit", "location": "{{location}}", "defaultBranch": "main", "tokenEnvVar": null}
                ],
                "backlogs": [
                    {"id": "{{BacklogId}}", "name": "Demo backlog", "sourceType": "{{sourceType}}", "baseUrl": null, "projectKey": {{ JsonSerializerSerialize(projectKey) }}, "tokenEnvVar": null, "repositoryIds": ["{{RepositoryId}}"]}
                ]
            }
            """;
    }

    private static string JsonSerializerSerialize(string? value) => value is null ? "null" : $"\"{value}\"";

    private void SetupItems(bool connected, string state, params (string Id, string ExternalId, string Title)[] items)
    {
        var itemJson = string.Join(",", items.Select(item =>
            $$"""{"id": "{{item.Id}}", "externalId": "{{item.ExternalId}}", "itemTypeName": "Issue", "title": "{{item.Title}}", "description": "d", "createdAt": "2027-01-01T10:00:00Z", "state": "Open", "taskId": null, "taskState": null}"""));
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/items/kept"] = $"[{itemJson}]";
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/changes"] = "[]";
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/items"] =
            $$"""{"connected": {{(connected ? "true" : "false").ToLowerInvariant()}}, "state": "{{state}}", "items": [{{itemJson}}]}""";
    }

    private void SetupItemsWithTasks(bool connected, params (string Id, string ExternalId, string Title, string TaskId, string TaskState)[] items)
    {
        var itemJson = string.Join(",", items.Select(item =>
            $$"""{"id": "{{item.Id}}", "externalId": "{{item.ExternalId}}", "itemTypeName": "Issue", "title": "{{item.Title}}", "description": "d", "createdAt": "2027-01-01T10:00:00Z", "state": "Open", "taskId": {{(item.TaskId == "null" ? "null" : $"\"{item.TaskId}\"")}}, "taskState": {{(item.TaskState == "null" ? "null" : $"\"{item.TaskState}\"")}}, "run": {{(item.TaskState == "Started" ? "{\"state\":\"WaitingForUser\",\"step\":\"Approval\",\"since\":\"2027-01-01T10:00:00Z\"}" : "null")}}}"""));
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/items/kept"] = $"[{itemJson}]";
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/changes"] = "[]";
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/items"] =
            $$"""{"connected": {{(connected ? "true" : "false").ToLowerInvariant()}}, "state": "connected", "items": [{{itemJson}}]}""";
    }

    [Fact]
    public void CreateForms_AreHiddenUntilClicked()
    {
        this.SetupProject();
        using var context = this.ContextWith(new BunitContext());

        var repositories = context.Render<ProjectRepositorySettings>(parameters => parameters.Add(p => p.Id, Guid.Parse(ProjectId)));
        repositories.FindAll("#repo-name").ShouldBeEmpty();
        repositories.FindAll("button").Single(button => button.TextContent.Trim() == "New repository").Click();
        repositories.Find("#repo-name").ShouldNotBeNull();

        var backlog = context.Render<ProjectBacklogSettings>(parameters => parameters.Add(p => p.Id, Guid.Parse(ProjectId)));
        backlog.FindAll("#backlog-name").ShouldBeEmpty();
        backlog.FindAll("button").Single(button => button.TextContent.Trim() == "New backlog").Click();
        backlog.Find("#backlog-name").ShouldNotBeNull();
    }

    [Fact]
    public void NewItem_OpensAtTheSide()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected");
        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectBacklog>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.FindAll("#item-title").ShouldBeEmpty();
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "New item").Click();
        cut.Find(".side #item-title").Change("Cart loses items");
        cut.Find(".side form").Submit();

        this.handler.Requests.ShouldContain(r => r.Method == "POST" && r.Path.EndsWith("/items", StringComparison.Ordinal) && r.Body.Contains("Cart loses items", StringComparison.Ordinal));
        cut.FindAll(".side").ShouldBeEmpty();
    }

    [Fact]
    public void NewRepository_CanBeCancelled()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected");
        this.handler.Responses[$"api/projects/{ProjectId}/repositories/{RepositoryId}/state"] =
            """{"state": "connected"}""";
        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectRepositorySettings>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.FindAll("button").Single(button => button.TextContent.Trim() == "New repository").Click();
        cut.Find("#repo-name").Change("Repo A");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();
        cut.Markup.ShouldNotContain("id=\"repo-name\"");
    }

    [Fact]
    public void NewBacklog_IsSavedAndTheFormCloses()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected");
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs"] =
            $$"""{"id": "{{BacklogId}}", "name": "New backlog", "sourceType": "local", "baseUrl": null, "projectKey": null, "tokenEnvVar": null, "repositoryIds": []}""";
        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectBacklogSettings>(parameters => parameters.Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.FindAll("button").Single(button => button.TextContent.Trim() == "New backlog").Click();
        cut.Find("#backlog-name").Change("New backlog");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Add backlog").Click();

        var post = this.handler.Requests.Single(request => request.Method == "POST"
            && request.Path == $"api/projects/{ProjectId}/backlogs");
        post.Body.ShouldContain("New backlog");
        cut.Markup.ShouldNotContain("id=\"backlog-name\"");
    }

    [Fact]
    public void EditBacklog_LoadsExistingValuesIntoTheFormAndSendsPut()
    {
        this.SetupProject(sourceType: "GitHub", projectKey: "2-Solution/AgentFlowCode");
        this.SetupItems(connected: true, state: "connected", ("00000000-0000-0000-0000-000000000009", "#1", "Fix login"));
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}"] =
            $$"""{"id": "{{BacklogId}}", "name": "Renamed backlog", "sourceType": "github", "baseUrl": null, "projectKey": "2-Solution/AgentFlowCode", "tokenEnvVar": null, "repositoryIds": []}""";

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectBacklogSettings>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        var backlogRow = cut.FindAll(".backlog-row").Single(block => block.TextContent.Contains("Demo backlog"));
        backlogRow.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == "Edit").Click();

        var nameInput = cut.Find("#backlog-name");
        nameInput.GetAttribute("value").ShouldBe("Demo backlog");
        cut.Find("#backlog-key").GetAttribute("value").ShouldBe("2-Solution/AgentFlowCode");

        nameInput.Change("Renamed backlog");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Save backlog").Click();

        var put = this.handler.Requests.Single(request => request.Method == "PUT"
            && request.Path == $"api/projects/{ProjectId}/backlogs/{BacklogId}");
        put.Body.ShouldContain("Renamed backlog");
        cut.Markup.ShouldNotContain("id=\"backlog-name\"");
    }

    [Fact]
    public void EditRepository_LoadsExistingValuesIntoTheFormAndSendsPut()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected");
        this.handler.Responses[$"api/projects/{ProjectId}/repositories/{RepositoryId}/state"] =
            """{"state": "connected"}""";
        this.handler.Responses[$"api/projects/{ProjectId}/repositories/{RepositoryId}"] =
            $$"""{"id": "{{RepositoryId}}", "name": "Renamed repository", "sourceType": "LocalGit", "location": "/tmp/repo", "defaultBranch": "main", "tokenEnvVar": null}""";

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectRepositorySettings>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        var repositoryRow = cut.FindAll("table.af-table tbody tr")
            .Single(row => row.TextContent.Contains("Demo repository") && row.TextContent.Contains("Git on this server"));
        repositoryRow.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == "Edit").Click();

        var nameInput = cut.Find("#repo-name");
        nameInput.GetAttribute("value").ShouldBe("Demo repository");

        nameInput.Change("Renamed repository");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Save repository").Click();

        var put = this.handler.Requests.Single(request => request.Method == "PUT"
            && request.Path == $"api/projects/{ProjectId}/repositories/{RepositoryId}");
        put.Body.ShouldContain("Renamed repository");
        put.Body.ShouldContain("\"sourceType\":\"git\"");
        cut.Markup.ShouldNotContain("id=\"repo-name\"");
    }

    [Fact]
    public void Backlog_ShowsPartsBelowTheWhole_AndFoldsThem()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected", (Whole, "#1", "Checkout"), (Part, "#2", "Ask for the address once"));
        var kept = $"api/projects/{ProjectId}/backlogs/{BacklogId}/items/kept";
        this.handler.Responses[kept] = this.handler.Responses[kept].Replace("\"title\": \"Ask", $"\"parentId\": \"{Whole}\", \"title\": \"Ask", StringComparison.Ordinal);
        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectBacklog>(parameters => parameters.Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.FindAll(".item-title a").Select(a => a.TextContent).ShouldBe(["Checkout", "Ask for the address once"]);
        cut.FindAll(".item-row")[1].GetAttribute("style").ShouldBe("--depth: 1");
        cut.Find(".item-title a").GetAttribute("href").ShouldBe($"projects/{ProjectId}/backlog/{Whole}"); // A page of its own, no panel.

        cut.Find("button.item-fold").Click();
        cut.FindAll(".item-row").ShouldHaveSingleItem();
    }

    [Fact]
    public void Board_MovesACard_WithTheKeyboard()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected", (Whole, "#1", "Checkout"));
        this.handler.Responses[$"api/projects/{ProjectId}/backlogs/{BacklogId}/items/{Whole}/state"] = "{}";
        using var context = this.ContextWith(new BunitContext());
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo($"projects/{ProjectId}/backlog?view=board");
        var cut = context.Render<ProjectBacklog>(parameters => parameters.Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.FindAll(".board-lane h2").Select(h => h.TextContent.Trim()).ShouldBe(["To do 1", "In progress 0", "Done 0"]);
        cut.Find(".board-card a").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowRight", ShiftKey = true });

        this.handler.Requests.Single(r => r.Method == "PUT").Body.ShouldContain("InProgress");
    }

    [Fact]
    public void Item_IsAPageOfItsOwn_WhereItsRunStarts()
    {
        this.SetupProject(sourceType: "GitHub", projectKey: "2-Solution/AgentFlowCode");
        this.SetupItems(connected: true, state: "connected", (Whole, "#1", "Fix login"));
        this.handler.Responses["api/tasks"] = """{"task": {"id": "00000000-0000-0000-0000-000000000010", "title": "Fix login", "description": "d", "createdAt": "2027-01-01T10:00:00Z"}, "runId": "00000000-0000-0000-0000-000000000012", "runState": "Running"}""";
        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<BacklogItemPage>(parameters => parameters.Add(p => p.Id, Guid.Parse(ProjectId)).Add(p => p.Item, Guid.Parse(Whole)));

        cut.Find("h1").TextContent.ShouldBe("Fix login");
        cut.Find(".item-text").TextContent.ShouldBe("d");
        cut.FindAll("button").ShouldNotContain(b => b.TextContent.Trim() == "Edit"); // Its text belongs to the tracker.
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Start the run").Click();

        this.handler.Requests.Single(r => r.Method == "POST" && r.Path == "api/tasks").Body.ShouldContain($"\"backlogItemId\":\"{Whole}\"");
    }

    [Fact]
    public void NotConnectedBacklog_ShowsStateInsteadOfItems()
    {
        this.SetupProject(sourceType: "GitHub", projectKey: "2-Solution/AgentFlowCode");
        this.SetupItems(connected: false, state: "http_401");

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectBacklog>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.Markup.ShouldContain("http_401");
        cut.Find(".error-text a").GetAttribute("href").ShouldBe($"projects/{ProjectId}/settings/backlogs");
    }

    [Fact]
    public void ConnectionRows_ShowStateDotsPerState()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected");
        this.handler.Responses[$"api/projects/{ProjectId}/repositories/{RepositoryId}/state"] =
            """{"state": "connected"}""";

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectOverview>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        // A dot with its text, never the colour alone; the backlog tells its number of tickets instead.
        cut.FindAll(".conn-dot-connected").Count.ShouldBe(1);
        cut.Markup.ShouldContain("connected");
        cut.Find(".over-side").TextContent.ShouldContain("0 open, 0 in all");
    }

    [Fact]
    public void AutomationSettings_RenderEditableAndSaveThroughTheApi()
    {
        this.SetupProject();
        this.SetupItems(connected: true, state: "connected");

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectSettings>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        // Always editable (issue #7 pattern): no disclosure click needed.
        var checkbox = cut.Find("#automation-auto-create");
        checkbox.HasAttribute("checked").ShouldBeTrue();

        cut.Find("#automation-required-state").Change("InProgress");
        cut.Find("#automation-start-mode").Change("Automatic");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Save automation").Click();

        var put = this.handler.Requests.Single(request => request.Method == "PUT"
            && request.Path == $"api/projects/{ProjectId}/automation-settings");
        put.Body.ShouldContain("\"autoCreateTasks\":true");
        put.Body.ShouldContain("\"requiredItemState\":\"InProgress\"");
        put.Body.ShouldContain("\"startMode\":\"Automatic\"");
    }

    [Fact]
    public void AttachedTask_IsStarted_InsteadOfMadeAgain()
    {
        this.SetupProject();
        this.SetupItemsWithTasks(connected: true,
            ("00000000-0000-0000-0000-000000000009", "#1", "Fix login", "00000000-0000-0000-0000-000000000010", "Created"));
        this.handler.Responses["api/tasks"] = """
            {"runId": "00000000-0000-0000-0000-000000000012", "runState": "Running"}
            """;
        this.handler.Responses["api/tasks/00000000-0000-0000-0000-000000000010/runs"] = """
            {"runId": "00000000-0000-0000-0000-000000000012", "runState": "Running"}
            """;

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<BacklogItemPage>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)).Add(p => p.Item, Guid.Parse(Whole)));

        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Start the run").Click();

        var post = this.handler.Requests.Single(request => request.Method == "POST"
            && request.Path == "api/tasks/00000000-0000-0000-0000-000000000010/runs");
        post.Path.ShouldBe("api/tasks/00000000-0000-0000-0000-000000000010/runs");
    }

    [Fact]
    public void StartedTask_ShowsTheStartedBadge()
    {
        this.SetupProject();
        this.SetupItemsWithTasks(connected: true,
            ("00000000-0000-0000-0000-000000000009", "#1", "Fix login", "00000000-0000-0000-0000-000000000010", "Started"));

        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<ProjectBacklog>(parameters => parameters
            .Add(p => p.Id, Guid.Parse(ProjectId)));

        cut.Markup.ShouldContain("Waiting for you");
        cut.Find(".item-row").GetAttribute("data-mark")!.ShouldContain("WaitingForUser"); // Lights up when that changes.
    }

    [Fact]
    public void ConnectionDot_RendersClassAndTextPerState()
    {
        using var context = NewContext();

        var connected = Render(context, "connected");
        connected.ShouldContain("conn-dot-connected");
        connected.ShouldContain(">connected<");

        Render(context, "misconfigured").ShouldContain("conn-dot-failed");
        Render(context, "unreachable").ShouldContain("conn-dot-failed");

        var httpError = Render(context, "http_401");
        httpError.ShouldContain("conn-dot-failed");
        httpError.ShouldContain("http_401");

        Render(context, "not_connected_yet").ShouldContain("conn-dot-unchecked");
        Render(context, "not_checked").ShouldContain("conn-dot-unchecked");

        var uncheckedDot = Render(context, null);
        uncheckedDot.ShouldContain("conn-dot-unchecked");
        uncheckedDot.ShouldContain("not checked");
    }

    private static string Render(BunitContext context, string? state)
    {
        var cut = context.Render<ConnectionDot>(parameters => parameters.Add(p => p.State, state));
        return cut.Markup;
    }

    [Fact]
    public void ProjectsPage_NewProjectFormIsHiddenUntilClicked()
    {
        this.handler.Responses["api/projects"] = "[]";
        using var context = this.ContextWith(new BunitContext());
        var cut = context.Render<Projects>();

        cut.Markup.ShouldNotContain("id=\"proj-name\"");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "New project").Click();
        cut.Find("#proj-name").ShouldNotBeNull();
    }

    public void Dispose()
    {
        this.handler.Dispose();
    }

    /// <summary>
    /// Serves fixed JSON bodies and records every request (method, path and
    /// body) so tests can assert on the PUT/POST calls the pages make.
    /// </summary>
    private sealed class RecordingHttpHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        public List<(string Method, string Path, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            this.Requests.Add((request.Method.Method, path, body));

            if (this.Responses.TryGetValue(path, out var response))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(response, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        return context;
    }
}
