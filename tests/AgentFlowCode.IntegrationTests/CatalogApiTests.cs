namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using Xunit;

/// <summary>
/// CRUD flows of the catalog API over the real HTTP stack: workflows
/// (incl. validate, spec and render), inference servers, projects with
/// repositories, backlogs and backlog items.
/// </summary>
public sealed class CatalogApiTests : IClassFixture<AgentFlowWebApplicationFactory>
{
    private readonly AgentFlowWebApplicationFactory factory;

    public CatalogApiTests(AgentFlowWebApplicationFactory factory) => this.factory = factory;

    [Fact]
    public async Task WorkflowLifecycle_ValidateCreateSpecRoundTripRenderDelete()
    {
        var client = this.factory.CreateClient();

        // Validation without persistence: valid and invalid YAML.
        var valid = await client.PostAsJsonAsync("/api/workflows/validate", new { yaml = SampleYaml });
        valid.StatusCode.ShouldBe(HttpStatusCode.OK);
        var validation = await valid.Content.ReadFromJsonAsync<JsonElement>();
        validation.GetProperty("isValid").GetBoolean().ShouldBeTrue();
        validation.GetProperty("workflowId").GetString().ShouldBe("catalog-test");

        var invalid = await client.PostAsJsonAsync("/api/workflows/validate", new { yaml = "kind: Workflow\nactions: []" });
        var invalidResult = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        invalidResult.GetProperty("isValid").GetBoolean().ShouldBeFalse();
        invalidResult.GetProperty("errors").EnumerateArray().ShouldNotBeEmpty();

        // Create.
        var createResponse = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = "Catalog test",
            description = "Created by CatalogApiTests",
            version = "1.0",
            yaml = SampleYaml,
        });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("workflowId").GetString().ShouldBe("catalog-test");
        created.GetProperty("graph").GetProperty("nodes").GetArrayLength().ShouldBe(2);

        // Invalid YAML is rejected with validation problems.
        var badCreate = await client.PostAsJsonAsync("/api/workflows", new { name = "bad", description = "", version = "1.0", yaml = "kind: Workflow" });
        badCreate.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Spec round trip: the structured form reflects the inference bindings.
        var specResponse = await client.GetAsync($"/api/workflows/{id}/spec");
        specResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var spec = await specResponse.Content.ReadFromJsonAsync<JsonElement>();
        spec.GetProperty("inferenceDefault").GetString().ShouldBe("local-aipc");
        spec.GetProperty("nodes").EnumerateArray().First().GetProperty("inference").GetString().ShouldBe("fast-inference");

        // Render the spec back to YAML: valid and with the inference section.
        var renderResponse = await client.PostAsJsonAsync("/api/workflows/render", spec);
        renderResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var render = await renderResponse.Content.ReadFromJsonAsync<JsonElement>();
        render.GetProperty("isValid").GetBoolean().ShouldBeTrue();
        render.GetProperty("yaml").GetString().ShouldContain("inference:");

        // Delete.
        var delete = await client.DeleteAsync($"/api/workflows/{id}");
        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task InferenceSystemLifecycle_CreateRejectDuplicateDelete()
    {
        var client = this.factory.CreateClient();
        var name = $"is-{Guid.NewGuid():N}"[..20];

        var create = await client.PostAsJsonAsync("/api/inference-systems", new
        {
            name,
            type = "openai-compatible",
            baseUrl = "http://localhost:9/v1",
            defaultModel = "test-model",
            models = new[] { "test-model", "other-model" },
            apiKeyEnvVar = "TEST_API_KEY",
            notes = "integration test entry",
            isDefault = false,
        });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("apiKeyEnvVar").GetString().ShouldBe("TEST_API_KEY");

        // Unknown type is rejected.
        var bad = await client.PostAsJsonAsync("/api/inference-systems", new
        {
            name = name + "x",
            type = "antropic",
            baseUrl = "http://localhost:9/v1",
            defaultModel = "m",
            isDefault = false,
        });
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Duplicate name conflicts.
        var duplicate = await client.PostAsJsonAsync("/api/inference-systems", new
        {
            name,
            type = "openai-compatible",
            baseUrl = "http://localhost:9/v1",
            defaultModel = "m",
            isDefault = false,
        });
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Non-absolute base URL is rejected.
        var noUrl = await client.PostAsJsonAsync("/api/inference-systems", new
        {
            name = name + "y",
            type = "openai-compatible",
            baseUrl = "not a url",
            defaultModel = "m",
            isDefault = false,
        });
        noUrl.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var delete = await client.DeleteAsync($"/api/inference-systems/{id}");
        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ProjectLifecycle_DefaultsNestedAggregatesAndBacklogItems()
    {
        var client = this.factory.CreateClient();

        // Default creation: one local backlog, and no repository nobody named (ADR 0058).
        var create = await client.PostAsJsonAsync("/api/projects", new { name = $"Project {Guid.NewGuid():N}", description = "Catalog test" });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var project = await create.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = project.GetProperty("id").GetGuid();
        project.GetProperty("repositories").GetArrayLength().ShouldBe(0);
        project.GetProperty("backlogs").GetArrayLength().ShouldBe(1);
        var backlogId = project.GetProperty("backlogs")[0].GetProperty("id").GetGuid();

        // Nested repository with an unknown source type is rejected.
        var badRepo = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "bad",
            sourceType = "svn",
            location = "/tmp",
        });
        badRepo.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // A github repository without a token env var reference stays allowed
        // (the token is optional; only its storage form is constrained to
        // env-var references).
        var noToken = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "No token",
            sourceType = "github",
            location = "https://github.com/example/repo",
            defaultBranch = "main",
        });
        noToken.StatusCode.ShouldBe(HttpStatusCode.Created);

        // A valid second repository.
        var repo = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Second repo",
            sourceType = "github",
            location = "https://github.com/example/repo",
            defaultBranch = "main",
            tokenEnvVar = "GITHUB_TOKEN",
        });
        repo.StatusCode.ShouldBe(HttpStatusCode.Created);
        var repoDto = await repo.Content.ReadFromJsonAsync<JsonElement>();
        var secondRepoId = repoDto.GetProperty("id").GetGuid();

        // Backlog items of the local backlog: list, add, delete.
        var items = await client.GetAsync($"/api/projects/{projectId}/backlogs/{backlogId}/items");
        items.StatusCode.ShouldBe(HttpStatusCode.OK);
        var itemsDto = await items.Content.ReadFromJsonAsync<JsonElement>();
        itemsDto.GetProperty("connected").GetBoolean().ShouldBeTrue();

        var addItem = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/items",
            new { title = "Implement the login", description = "From the test" });
        addItem.StatusCode.ShouldBe(HttpStatusCode.Created);
        var item = await addItem.Content.ReadFromJsonAsync<JsonElement>();
        var itemId = item.GetProperty("id").GetGuid();

        var deleteItem = await client.DeleteAsync($"/api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}");
        deleteItem.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // A non-local backlog reports "not connected yet" for its items.
        var remoteBacklog = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "Jira backlog",
            sourceType = "jira",
            baseUrl = "http://127.0.0.1:1",
            projectKey = "EX",
            tokenEnvVar = "JIRA_TOKEN",
            repositoryIds = new[] { secondRepoId },
        });
        remoteBacklog.StatusCode.ShouldBe(HttpStatusCode.Created);
        var remoteBacklogDto = await remoteBacklog.Content.ReadFromJsonAsync<JsonElement>();
        var remoteBacklogId = remoteBacklogDto.GetProperty("id").GetGuid();

        var remoteItems = await client.GetAsync($"/api/projects/{projectId}/backlogs/{remoteBacklogId}/items");
        remoteItems.StatusCode.ShouldBe(HttpStatusCode.OK);
        var remoteItemsDto = await remoteItems.Content.ReadFromJsonAsync<JsonElement>();
        remoteItemsDto.GetProperty("connected").GetBoolean().ShouldBeFalse();
        remoteItemsDto.GetProperty("state").GetString().ShouldBe("unreachable");

        // Adding an item to a non-local backlog is rejected.
        var remoteAdd = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs/{remoteBacklogId}/items", new { title = "x" });
        remoteAdd.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // A referenced workflow/project cannot be deleted while tasks use them.
        // ADR 0013: the task never chooses the workflow — it is derived from
        // the backlog item's type through the backlog wiring.
        var workflow = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Task wf {Guid.NewGuid():N}",
            description = "",
            version = "1.0",
            yaml = SampleYaml,
        });
        var workflowDto = await workflow.Content.ReadFromJsonAsync<JsonElement>();
        var workflowId = workflowDto.GetProperty("id").GetGuid();
        var wire = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/mappings",
            new { itemTypeName = "Story", workflowId });
        if (wire.StatusCode != HttpStatusCode.Created)
        {
            throw new Xunit.Sdk.XunitException(
                $"Mapping wiring failed: {await wire.Content.ReadAsStringAsync()}");
        }

        var blockItem = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/backlogs/{backlogId}/items",
            new { title = "Task blocks deletion", description = "From the test" });
        blockItem.StatusCode.ShouldBe(HttpStatusCode.Created);
        var blockItemDto = await blockItem.Content.ReadFromJsonAsync<JsonElement>();

        var task = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId,
            backlogItemId = blockItemDto.GetProperty("id").GetGuid(),
            title = "Task blocks deletion",
            description = "From the test",
        });
        if (task.StatusCode != HttpStatusCode.Created)
        {
            throw new Xunit.Sdk.XunitException(
                $"Task creation failed: {await task.Content.ReadAsStringAsync()}");
        }

        var projectDelete = await client.DeleteAsync($"/api/projects/{projectId}");
        projectDelete.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var workflowDelete = await client.DeleteAsync($"/api/workflows/{workflowId}");
        workflowDelete.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task RepositoryStateProbe_AsksTheRepository()
    {
        // Issue #7: repository rows show a connection state dot; the probe
        // endpoint is the lightweight source for it.
        var client = this.factory.CreateClient();

        var create = await client.PostAsJsonAsync("/api/projects", new { name = $"Project {Guid.NewGuid():N}", description = "state probe" });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var project = await create.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = project.GetProperty("id").GetGuid();

        // A localGit location that does not exist below the root: unreachable,
        // not an error.
        var missing = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Missing directory",
            sourceType = "localGit",
            location = $"definitely-not-there-{Guid.NewGuid():N}",
        });
        missing.StatusCode.ShouldBe(HttpStatusCode.Created);
        var missingId = (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var missingState = await client.GetAsync($"/api/projects/{projectId}/repositories/{missingId}/state");
        missingState.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await missingState.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString()
            .ShouldBe("unreachable");

        // Nobody answers there, and the page says so.
        var remote = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new { name = "Elsewhere", sourceType = "git", location = "http://127.0.0.1:9/shop.git" });
        remote.StatusCode.ShouldBe(HttpStatusCode.Created);
        var remoteId = (await remote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await client.GetFromJsonAsync<JsonElement>($"/api/projects/{projectId}/repositories/{remoteId}/state")).GetProperty("state").GetString().ShouldBe("unreachable");

        // Unknown repository: 404.
        var unknown = await client.GetAsync($"/api/projects/{projectId}/repositories/{Guid.NewGuid()}/state");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("git", "https://ada:secret@git.example.org/r", "password")]
    [InlineData("git", "file:///etc", "https or ssh")]
    [InlineData("git", "ext::sh -c id", "https or ssh")]
    [InlineData("git", "../other", "https or ssh")]
    [InlineData("github", "", "required")]
    public async Task Repository_TakesNoOtherAddress(string source, string location, string expected)
    {
        var client = this.factory.CreateClient();
        var project = await (await client.PostAsJsonAsync("/api/projects", new { name = $"P {Guid.NewGuid():N}", description = "" })).Content.ReadFromJsonAsync<JsonElement>();
        var answer = await client.PostAsJsonAsync($"/api/projects/{project.GetProperty("id").GetGuid()}/repositories", new { name = "r", sourceType = source, location });
        answer.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await answer.Content.ReadAsStringAsync()).ShouldContain(expected);
    }

    [Fact]
    public async Task CreateProject_KeepsTheWorkflowOfItsBacklog()
    {
        var client = this.factory.CreateClient();
        var workflow = (await client.GetFromJsonAsync<JsonElement>("/api/workflows"))[0].GetProperty("id").GetGuid();

        var created = await client.PostAsJsonAsync("/api/projects", new
        {
            name = $"Project {Guid.NewGuid():N}", description = string.Empty,
            backlog = new { name = "Ideas", sourceType = "Local", defaultWorkflowId = workflow },
        });

        (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("backlogs")[0].GetProperty("defaultWorkflowId").GetGuid().ShouldBe(workflow);
    }

    [Fact]
    public async Task CreateBacklog_HonorsTheDefaultWorkflowId()
    {
        // Regression (issue #7): the create form offers the ADR 0013 fallback
        // workflow; the create path must persist it (the update path always
        // did).
        var client = this.factory.CreateClient();

        var workflow = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Default wf {Guid.NewGuid():N}",
            description = "",
            version = "1.0",
            yaml = SampleYaml,
        });
        workflow.StatusCode.ShouldBe(HttpStatusCode.Created);
        var workflowId = (await workflow.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var create = await client.PostAsJsonAsync("/api/projects", new { name = $"Project {Guid.NewGuid():N}", description = "default workflow" });
        var projectId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var backlog = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "With default",
            sourceType = "local",
            defaultWorkflowId = workflowId,
        });
        backlog.StatusCode.ShouldBe(HttpStatusCode.Created);
        var backlogId = (await backlog.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var detail = await client.GetAsync($"/api/projects/{projectId}");
        var detailDto = await detail.Content.ReadFromJsonAsync<JsonElement>();
        var created = detailDto.GetProperty("backlogs").EnumerateArray()
            .Single(b => b.GetProperty("id").GetGuid() == backlogId);
        created.GetProperty("defaultWorkflowId").GetGuid().ShouldBe(workflowId);
    }

    private const string SampleYaml = """
        kind: Workflow
        id: catalog-test
        title: Catalog test
        description: Created by CatalogApiTests
        trigger:
          kind: OnTaskCreated
        inference:
          default: local-aipc
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
              inference: fast-inference
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
        """;
}