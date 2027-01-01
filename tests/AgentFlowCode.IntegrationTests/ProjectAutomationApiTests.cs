namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentFlowCode.Application;
using Shouldly;
using Xunit;

/// <summary>
/// End-to-end tests for the project task automation (ADR 0023, issue #9):
/// settings round-trip, the default auto-create of one task per qualifying
/// backlog item (idempotent on refetch), the required-state filter and the
/// automatic start mode over the real HTTP stack.
/// </summary>
public sealed class ProjectAutomationApiTests : IClassFixture<AgentFlowWebApplicationFactory>
{
    private readonly AgentFlowWebApplicationFactory factory;

    public ProjectAutomationApiTests(AgentFlowWebApplicationFactory factory) => this.factory = factory;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    [Fact]
    public async Task Settings_RoundTripThroughTheApi()
    {
        var client = this.factory.CreateClient();
        var project = await this.SeedProjectAsync(client);

        var put = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/automation-settings",
            new { autoCreateTasks = true, requiredItemState = "InProgress", startMode = "Automatic" });
        put.StatusCode.ShouldBe(HttpStatusCode.OK);

        var updated = await this.GetProjectAsync(client, project.Id);
        updated.AutoCreateTasks.ShouldBeTrue();
        updated.RequiredItemState.ShouldBe("InProgress");
        updated.StartMode.ShouldBe("Automatic");
    }

    [Fact]
    public async Task Settings_WithInvalidEnumValues_AreRejected()
    {
        var client = this.factory.CreateClient();
        var project = await this.SeedProjectAsync(client);

        var response = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/automation-settings",
            new { autoCreateTasks = true, requiredItemState = "exploded", startMode = "maybe" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.ShouldContain(e => e.Contains("RequiredItemState"));
        problem.Errors.ShouldContain(e => e.Contains("StartMode"));
    }

    [Fact]
    public async Task DefaultAutomation_AttachesOneTaskPerItem_AndIsIdempotentOnRefetch()
    {
        var client = this.factory.CreateClient();
        var project = await this.SeedWiredProjectAsync(client);
        var backlog = project.Backlogs.Single();

        var first = await this.ListItemsAsync(client, project.Id, backlog.Id);
        first.ShouldNotBeNull();
        var item = first.Items.ShouldHaveSingleItem();
        item.TaskId.ShouldNotBeNull();
        item.TaskState.ShouldBe("Created");

        // A refetch (page reload, issue #7 style) attaches nothing new.
        var second = await this.ListItemsAsync(client, project.Id, backlog.Id);
        second!.Items.Single().TaskId.ShouldBe(item.TaskId);

        var tasks = await client.GetFromJsonAsync<List<TaskSummary>>("/api/tasks", Json);
        tasks!.Single(t => t.BacklogItemId == item.Id).Id.ShouldBe(item.TaskId!.Value);
    }

    [Fact]
    public async Task RequiredItemState_ExcludesNonQualifyingItems()
    {
        var client = this.factory.CreateClient();
        var project = await this.SeedWiredProjectAsync(client);
        var backlog = project.Backlogs.Single();

        await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/automation-settings",
            new { autoCreateTasks = true, requiredItemState = "InProgress", startMode = "Manual" });

        var items = await this.ListItemsAsync(client, project.Id, backlog.Id);
        items!.Items.Single().TaskId.ShouldBeNull();
    }

    [Fact]
    public async Task StartModeAutomatic_StartsTheRunThroughTheExistingStartPath()
    {
        var client = this.factory.CreateClient();
        var project = await this.SeedWiredProjectAsync(client);
        var backlog = project.Backlogs.Single();

        await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/automation-settings",
            new { autoCreateTasks = true, requiredItemState = "Open", startMode = "Automatic" });

        var items = await this.ListItemsAsync(client, project.Id, backlog.Id);
        var item = items!.Items.Single();
        item.TaskId.ShouldNotBeNull();
        item.TaskState.ShouldBe("Started");

        var run = await client.GetAsync($"/api/tasks/{item.TaskId}/runs/latest");
        run.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ItemAlreadyHavingTask_RejectsAManualSecondTask()
    {
        var client = this.factory.CreateClient();
        var project = await this.SeedWiredProjectAsync(client);
        var backlog = project.Backlogs.Single();

        var items = await this.ListItemsAsync(client, project.Id, backlog.Id);
        var item = items!.Items.Single();
        item.TaskId.ShouldNotBeNull();

        var response = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = project.Id,
            backlogItemId = item.Id,
            title = "Duplicate task",
            description = string.Empty,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Seeds a project (defaults: auto-create on, Open, Manual).</summary>
    private async Task<ProjectDetail> SeedProjectAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/projects", new { name = $"Automation {Guid.NewGuid():N}", description = "" });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<ProjectDetail>())!;
    }

    /// <summary>Seeds the project with a workflow and the Story wiring (ADR 0013).</summary>
    private async Task<ProjectDetail> SeedWiredProjectAsync(HttpClient client)
    {
        var project = await this.SeedProjectAsync(client);

        var workflowResponse = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Automation workflow {Guid.NewGuid():N}",
            description = string.Empty,
            version = "1.0",
            yaml = SampleWorkflows.ArchitectImplementerReviewerAuto,
        });
        workflowResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var workflow = await workflowResponse.Content.ReadFromJsonAsync<WorkflowDetail>();

        var backlog = project.Backlogs.Single();
        var mapping = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/mappings",
            new { itemTypeName = "Story", workflowId = workflow!.Id });
        mapping.StatusCode.ShouldBe(HttpStatusCode.Created);

        var item = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/items",
            new { title = "Automated backlog item" });
        item.StatusCode.ShouldBe(HttpStatusCode.Created);

        return project;
    }

    private async Task<ProjectDetail?> GetProjectAsync(HttpClient client, Guid projectId)
    {
        var response = await client.GetAsync($"/api/projects/{projectId}");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectDetail>();
    }

    private async Task<BacklogItems?> ListItemsAsync(HttpClient client, Guid projectId, Guid backlogId)
    {
        var response = await client.GetAsync($"/api/projects/{projectId}/backlogs/{backlogId}/items");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BacklogItems>();
    }

    private sealed record ProjectDetail(
        Guid Id,
        string Name,
        bool AutoCreateTasks,
        string RequiredItemState,
        string StartMode,
        [property: JsonPropertyName("backlogs")] IReadOnlyList<BacklogRef> Backlogs);

    private sealed record BacklogRef(Guid Id);

    private sealed record WorkflowDetail(Guid Id, string Name);

    private sealed record BacklogItems(IReadOnlyList<AutomationItem> Items);

    private sealed record AutomationItem(
        Guid Id,
        string? ExternalId,
        Guid? TaskId,
        string? TaskState);

    private sealed record TaskSummary(Guid Id, Guid? BacklogItemId);

    private sealed record ValidationProblem(string[] Errors);
}
