namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using Xunit;

/// <summary>
/// End-to-end flows of the repo workflow derivation (ADR 0020) over the real
/// HTTP stack: preview from a fixture repository below the filesystem root,
/// adoption as project custom workflow, the resolution order for task
/// creation and the export as backlog task.
/// </summary>
public sealed class WorkflowPreviewApiTests : IClassFixture<AgentFlowWebApplicationFactory>
{
    private readonly AgentFlowWebApplicationFactory factory;

    public WorkflowPreviewApiTests(AgentFlowWebApplicationFactory factory) => this.factory = factory;

    [Fact]
    public async Task PreviewAdoptResolveAndExport_FullFlow()
    {
        var client = this.factory.CreateClient();

        // Fixture repository below the filesystem root.
        const string repoDir = "preview-repo";
        WriteRepo(Path.Combine(this.factory.ReposRoot, repoDir));

        // Project with the default local backlog; add the fixture repository.
        var project = await this.CreateProjectAsync(client);
        var projectId = project.GetProperty("id").GetGuid();
        var backlogId = project.GetProperty("backlogs")[0].GetProperty("id").GetGuid();

        var repo = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Fixture repo",
            sourceType = "localGit",
            location = repoDir,
        });
        repo.StatusCode.ShouldBe(HttpStatusCode.Created);
        var repoDto = await repo.Content.ReadFromJsonAsync<JsonElement>();
        var repositoryId = repoDto.GetProperty("id").GetGuid();

        // Preview: skills and guidelines map to roles, pipeline jobs to
        // stages in order; the report lists the contributing files; the YAML
        // round-trips and the graph mirrors the draft.
        var preview = await client.PostAsync(
            $"/api/projects/{projectId}/repositories/{repositoryId}/workflow-preview", null);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var previewDto = await preview.Content.ReadFromJsonAsync<JsonElement>();
        previewDto.GetProperty("hasDraft").GetBoolean().ShouldBeTrue();
        previewDto.GetProperty("refinedByLlm").GetBoolean().ShouldBeFalse();

        var nodes = previewDto.GetProperty("draft").GetProperty("nodes");
        var roles = nodes.EnumerateArray().Select(n => n.GetProperty("role").GetString()).ToList();
        roles.ShouldContain("demo-skill");
        roles.ShouldContain("agents-md");
        var buildIndex = roles.IndexOf("build");
        var testIndex = roles.IndexOf("test");
        buildIndex.ShouldBeGreaterThan(-1);
        testIndex.ShouldBeGreaterThan(buildIndex);

        previewDto.GetProperty("report").EnumerateArray().Select(e => e.GetProperty("file").GetString())
            .ShouldContain(f => f!.EndsWith("SKILL.md", StringComparison.Ordinal));
        var yaml = previewDto.GetProperty("yaml").GetString();
        yaml.ShouldNotBeNull();
        previewDto.GetProperty("graph").GetProperty("nodes").GetArrayLength()
            .ShouldBe(nodes.GetArrayLength());

        // Adopt: becomes a project-scoped workflow and the project assignment.
        const string workflowName = "Preview repo workflow";
        var adopt = await client.PostAsJsonAsync($"/api/projects/{projectId}/workflow", new
        {
            name = workflowName,
            yaml,
        });
        adopt.StatusCode.ShouldBe(HttpStatusCode.Created);
        var adoptDto = await adopt.Content.ReadFromJsonAsync<JsonElement>();
        var workflowId = adoptDto.GetProperty("workflowId").GetGuid();
        adoptDto.GetProperty("project").GetProperty("defaultWorkflowId").GetGuid().ShouldBe(workflowId);

        var workflow = await client.GetAsync($"/api/workflows/{workflowId}");
        workflow.StatusCode.ShouldBe(HttpStatusCode.OK);
        var workflowDto = await workflow.Content.ReadFromJsonAsync<JsonElement>();
        workflowDto.GetProperty("projectId").GetGuid().ShouldBe(projectId);

        // Resolution: a plain item now resolves to the adopted workflow.
        var item = await this.AddBacklogItemAsync(client, projectId, backlogId, "Implement the feature", "Task");
        var resolve = await client.GetAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/items/{item}/workflow");
        resolve.StatusCode.ShouldBe(HttpStatusCode.OK);
        var resolution = await resolve.Content.ReadFromJsonAsync<JsonElement>();
        resolution.GetProperty("workflowCatalogId").GetGuid().ShouldBe(workflowId);

        // The project assignment outranks the backlog default.
        var catalogWorkflow = await this.CreateCatalogWorkflowAsync(client, SampleYaml);
        var backlogUpdate = await client.PutAsJsonAsync($"/api/projects/{projectId}/backlogs/{backlogId}", new
        {
            name = "Default backlog",
            sourceType = "local",
            defaultWorkflowId = catalogWorkflow,
        });
        backlogUpdate.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stillAdopted = await client.GetAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/items/{item}/workflow");
        var stillAdoptedDto = await stillAdopted.Content.ReadFromJsonAsync<JsonElement>();
        stillAdoptedDto.GetProperty("workflowCatalogId").GetGuid().ShouldBe(workflowId);

        // The item-type mapping (ADR 0013) still outranks the project assignment.
        var wire = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/mappings",
            new { itemTypeName = "Story", workflowId = catalogWorkflow });
        wire.StatusCode.ShouldBe(HttpStatusCode.Created);
        var storyItem = await this.AddBacklogItemAsync(client, projectId, backlogId, "Write the story", "Story");
        var storyResolve = await client.GetAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/items/{storyItem}/workflow");
        var storyResolution = await storyResolve.Content.ReadFromJsonAsync<JsonElement>();
        storyResolution.GetProperty("workflowCatalogId").GetGuid().ShouldBe(catalogWorkflow);

        // Export: creates a "Task" backlog item with the workflow YAML, and
        // it shows up in the backlog items. No repository write happened.
        var export = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/workflow-export",
            new { name = workflowName, yaml });
        export.StatusCode.ShouldBe(HttpStatusCode.Created);
        var exportDto = await export.Content.ReadFromJsonAsync<JsonElement>();
        exportDto.GetProperty("itemTypeName").GetString().ShouldBe("Task");
        exportDto.GetProperty("title").GetString().ShouldContain(workflowName);
        exportDto.GetProperty("description").GetString().ShouldContain("kind: Workflow");

        var items = await client.GetAsync($"/api/projects/{projectId}/backlogs/{backlogId}/items");
        var itemsDto = await items.Content.ReadFromJsonAsync<JsonElement>();
        itemsDto.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("title").GetString())
            .ShouldContain(t => t!.Contains(workflowName, StringComparison.Ordinal));

        // Assignment change via the dedicated endpoint (and clearing).
        var assign = await client.PutAsJsonAsync($"/api/projects/{projectId}/workflow-assignment", new
        {
            workflowId = catalogWorkflow,
        });
        assign.StatusCode.ShouldBe(HttpStatusCode.OK);
        var assigned = await assign.Content.ReadFromJsonAsync<JsonElement>();
        assigned.GetProperty("defaultWorkflowId").GetGuid().ShouldBe(catalogWorkflow);

        var clear = await client.PutAsJsonAsync($"/api/projects/{projectId}/workflow-assignment", new
        {
            workflowId = Guid.Empty,
        });
        clear.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cleared = await clear.Content.ReadFromJsonAsync<JsonElement>();
        cleared.GetProperty("defaultWorkflowId").ValueKind.ShouldBe(JsonValueKind.Null);

        // Unknown workflow is rejected.
        var bad = await client.PutAsJsonAsync($"/api/projects/{projectId}/workflow-assignment", new
        {
            workflowId = Guid.NewGuid(),
        });
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Preview_WithoutRecognizableMaterial_ReportsEmptyDraft()
    {
        var client = this.factory.CreateClient();
        Directory.CreateDirectory(Path.Combine(this.factory.ReposRoot, "plain-repo", "docs"));
        await File.WriteAllTextAsync(
            Path.Combine(this.factory.ReposRoot, "plain-repo", "Program.cs"), "Console.WriteLine(1);");
        await File.WriteAllTextAsync(
            Path.Combine(this.factory.ReposRoot, "plain-repo", "docs", "readme.md"), "# Plain repo\n\nDocs only.");

        var project = await this.CreateProjectAsync(client);
        var projectId = project.GetProperty("id").GetGuid();
        var repo = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Plain repo",
            sourceType = "localGit",
            location = "plain-repo",
        });
        var repoDto = await repo.Content.ReadFromJsonAsync<JsonElement>();
        var repositoryId = repoDto.GetProperty("id").GetGuid();

        var preview = await client.PostAsync(
            $"/api/projects/{projectId}/repositories/{repositoryId}/workflow-preview", null);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var previewDto = await preview.Content.ReadFromJsonAsync<JsonElement>();
        previewDto.GetProperty("hasDraft").GetBoolean().ShouldBeFalse();
        previewDto.GetProperty("report").GetArrayLength().ShouldBeGreaterThan(0);
        previewDto.GetProperty("yaml").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Preview_ForMissingRepositoryDirectory_ReportsInsteadOfFailing()
    {
        var client = this.factory.CreateClient();
        var project = await this.CreateProjectAsync(client);
        var projectId = project.GetProperty("id").GetGuid();
        var repo = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Missing repo",
            sourceType = "localGit",
            location = "not-there",
        });
        var repoDto = await repo.Content.ReadFromJsonAsync<JsonElement>();
        var repositoryId = repoDto.GetProperty("id").GetGuid();

        var preview = await client.PostAsync(
            $"/api/projects/{projectId}/repositories/{repositoryId}/workflow-preview", null);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var previewDto = await preview.Content.ReadFromJsonAsync<JsonElement>();
        previewDto.GetProperty("hasDraft").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Preview_ForNonLocalRepository_IsRejected()
    {
        var client = this.factory.CreateClient();
        var project = await this.CreateProjectAsync(client);
        var projectId = project.GetProperty("id").GetGuid();
        var repo = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Remote",
            sourceType = "github",
            location = "https://github.com/example/repo",
            defaultBranch = "main",
        });
        var repoDto = await repo.Content.ReadFromJsonAsync<JsonElement>();
        var repositoryId = repoDto.GetProperty("id").GetGuid();

        var preview = await client.PostAsync(
            $"/api/projects/{projectId}/repositories/{repositoryId}/workflow-preview", null);
        preview.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AdoptWorkflow_WithInvalidYaml_IsRejected()
    {
        var client = this.factory.CreateClient();
        var project = await this.CreateProjectAsync(client);
        var projectId = project.GetProperty("id").GetGuid();

        var adopt = await client.PostAsJsonAsync($"/api/projects/{projectId}/workflow", new
        {
            name = "Broken",
            yaml = "kind: Workflow",
        });
        adopt.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Export_ToNonLocalBacklog_IsRejected()
    {
        var client = this.factory.CreateClient();
        var project = await this.CreateProjectAsync(client);
        var projectId = project.GetProperty("id").GetGuid();
        var backlogId = project.GetProperty("backlogs")[0].GetProperty("id").GetGuid();
        var backlogUpdate = await client.PutAsJsonAsync($"/api/projects/{projectId}/backlogs/{backlogId}", new
        {
            name = "Jira backlog",
            sourceType = "jira",
            baseUrl = "https://jira.example.com",
            projectKey = "EX",
            tokenEnvVar = "JIRA_TOKEN",
        });
        backlogUpdate.StatusCode.ShouldBe(HttpStatusCode.OK);

        var export = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/workflow-export",
            new { name = "w", yaml = SampleYaml });
        export.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    private async Task<JsonElement> CreateProjectAsync(HttpClient client)
    {
        var create = await client.PostAsJsonAsync("/api/projects", new
        {
            name = $"Preview {Guid.NewGuid():N}",
            description = "WorkflowPreviewApiTests",
        });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dto = await create.Content.ReadFromJsonAsync<JsonElement>();
        dto.GetProperty("backlogs")[0].GetProperty("name").GetString().ShouldNotBeNull();
        return dto;
    }

    private async Task<Guid> AddBacklogItemAsync(
        HttpClient client, Guid projectId, Guid backlogId, string title, string itemTypeName)
    {
        var add = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/items",
            new { title, description = "From the test", itemTypeName });
        add.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dto = await add.Content.ReadFromJsonAsync<JsonElement>();
        return dto.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateCatalogWorkflowAsync(HttpClient client, string yaml)
    {
        var create = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Catalog wf {Guid.NewGuid():N}",
            description = "",
            version = "1.0",
            yaml,
        });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dto = await create.Content.ReadFromJsonAsync<JsonElement>();
        return dto.GetProperty("id").GetGuid();
    }

    private static void WriteRepo(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, ".claude", "skills", "demo"));
        Directory.CreateDirectory(Path.Combine(root, ".github", "workflows"));
        Directory.CreateDirectory(Path.Combine(root, "docs", "adr"));

        File.WriteAllText(Path.Combine(root, ".claude", "skills", "demo", "SKILL.md"), """
            ---
            name: demo-skill
            description: Demonstrates the skill signal.
            ---

            # Demo skill
            """);
        File.WriteAllText(Path.Combine(root, "AGENTS.md"), "# Agent guidelines\n\nHow agents work here.");
        File.WriteAllText(Path.Combine(root, "CONTRIBUTING.md"), "# Contributing\n\nBranch naming and so on.");
        File.WriteAllText(Path.Combine(root, ".github", "workflows", "ci.yml"), """
            name: CI
            on: push
            jobs:
              build:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4
              test:
                runs-on: ubuntu-latest
                steps:
                  - run: dotnet test
            """);
        File.WriteAllText(Path.Combine(root, "docs", "adr", "0001-test.md"), "# 0001 - Test\n\n## Decision");
    }

    private const string SampleYaml = """
        kind: Workflow
        id: catalog-test
        title: Catalog test
        description: Created by WorkflowPreviewApiTests
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
        """;
}
