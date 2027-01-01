namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using Xunit;

/// <summary>
/// Regression tests for issue #2: project editing (PUT), the read-only
/// directory listing for the repository picker (ADR 0015), the GitHub
/// backlog source wiring (ADR 0016) and the seeded AgentFlow default
/// workflow converting to the structured spec (root cause of the broken
/// workflow detail page).
/// </summary>
public sealed class Issue2RegressionTests : IClassFixture<AgentFlowWebApplicationFactory>
{
    private readonly AgentFlowWebApplicationFactory factory;

    public Issue2RegressionTests(AgentFlowWebApplicationFactory factory) => this.factory = factory;

    [Fact]
    public async Task ProjectUpdate_ChangesNameAndDescription()
    {
        var client = this.factory.CreateClient();
        var create = await client.PostAsJsonAsync("/api/projects", new { name = $"P {Guid.NewGuid():N}", description = "before" });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var project = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = project.GetProperty("id").GetGuid();

        var update = await client.PutAsJsonAsync($"/api/projects/{id}", new { name = "Renamed project", description = "after" });
        update.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = await update.Content.ReadFromJsonAsync<JsonElement>();
        updated.GetProperty("name").GetString().ShouldBe("Renamed project");
        updated.GetProperty("description").GetString().ShouldBe("after");

        // An empty name is rejected; an unknown id is not found.
        var bad = await client.PutAsJsonAsync($"/api/projects/{id}", new { name = "", description = "" });
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var missing = await client.PutAsJsonAsync($"/api/projects/{Guid.NewGuid()}", new { name = "x", description = "" });
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task FilesystemDirectories_ListsSubdirectoriesOfTheRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agentflow-fs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "alpha"));
        Directory.CreateDirectory(Path.Combine(root, "beta", "nested"));
        try
        {
            using var factory = this.factory.WithWebHostBuilder(builder =>
                builder.UseSetting("Filesystem:Root", root));
            var client = factory.CreateClient();

            var list = await client.GetAsync("/api/filesystem/directories");
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            var listing = await list.Content.ReadFromJsonAsync<JsonElement>();
            listing.GetProperty("path").GetString().ShouldBe("");
            var names = listing.GetProperty("directories").EnumerateArray()
                .Select(d => d.GetProperty("name").GetString()).ToList();
            names.ShouldBe(["alpha", "beta"]);

            var descend = await client.GetAsync("/api/filesystem/directories?path=beta");
            descend.StatusCode.ShouldBe(HttpStatusCode.OK);
            var nested = await descend.Content.ReadFromJsonAsync<JsonElement>();
            nested.GetProperty("path").GetString().ShouldBe("beta");
            nested.GetProperty("directories").EnumerateArray().Single()
                .GetProperty("relativePath").GetString().ShouldBe("beta/nested");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("/etc")]
    [InlineData("../")]
    [InlineData("alpha/../../etc")]
    [InlineData("alpha/../..")]
    public async Task FilesystemDirectories_RejectsPathsOutsideTheRoot(string path)
    {
        var client = this.factory.CreateClient();

        var response = await client.GetAsync($"/api/filesystem/directories?path={Uri.EscapeDataString(path)}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task FilesystemDirectories_UnknownDirectoryIsNotFound()
    {
        var client = this.factory.CreateClient();

        var response = await client.GetAsync("/api/filesystem/directories?path=does-not-exist");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WorkflowLayout_IsStored_SurvivesAnEdit_AndCanBeCleared()
    {
        // Issue #22 / ADR 0032.
        var client = this.factory.CreateClient();
        var list = await client.GetFromJsonAsync<JsonElement>("/api/workflows");
        var url = $"/api/workflows/{list.EnumerateArray().First().GetProperty("id").GetGuid()}";
        (await client.PutAsJsonAsync(url + "/layout", new { architect = new[] { 0.5, -1 } })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var stored = await client.GetFromJsonAsync<JsonElement>(url);
        stored.GetProperty("layout").GetProperty("architect")[1].GetDouble().ShouldBe(-1);
        var edit = new { name = stored.GetProperty("name").GetString(), description = "edited", version = "1.1", yaml = stored.GetProperty("yaml").GetString() };
        (await client.PutAsJsonAsync(url, edit)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("layout").ValueKind.ShouldBe(JsonValueKind.Object);

        (await client.PutAsJsonAsync(url + "/layout", new { architect = new[] { 1.0 } })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync(url + "/layout", new { })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("layout").ValueKind.ShouldBe(JsonValueKind.Null);
        (await client.PutAsJsonAsync($"/api/workflows/{Guid.NewGuid()}/layout", new { })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SeededAgentFlowDefaultWorkflow_ConvertsToSpecAndGraph()
    {
        // Root cause of the broken workflow detail page (issue #2): the
        // seeded AgentFlow default workflow loops the architect's "revise"
        // back to the architect itself and the parser rejected self-loops —
        // the spec endpoint answered 400 and the page crashed on the
        // missing graph.
        var client = this.factory.CreateClient();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/workflows");
        var workflow = list.EnumerateArray()
            .Single(w => w.GetProperty("name").GetString() == "AgentFlow default workflow");
        var id = workflow.GetProperty("id").GetGuid();

        var spec = await client.GetAsync($"/api/workflows/{id}/spec");
        spec.StatusCode.ShouldBe(HttpStatusCode.OK);
        var specDto = await spec.Content.ReadFromJsonAsync<JsonElement>();
        specDto.GetProperty("id").GetString().ShouldBe("agentflow-default");
        specDto.GetProperty("nodes").GetArrayLength().ShouldBe(8);
        var approval = specDto.GetProperty("nodes").EnumerateArray()
            .Single(n => n.GetProperty("id").GetString() == "requirements-approval");
        approval.GetProperty("question").GetProperty("loopTarget").GetString().ShouldBe("architect");

        // The architect's question is the free-text understanding round
        // (ADR 0024): no choices, so the user types the answer.
        var architect = specDto.GetProperty("nodes").EnumerateArray()
            .Single(n => n.GetProperty("id").GetString() == "architect");
        architect.GetProperty("question").GetProperty("choices").GetArrayLength().ShouldBe(0);

        // The seeded sample carries the parallel review block (ADR 0017):
        // the spec's fork node has two branches, and the graph exposes the
        // fork node with split and rejoin edges plus the consolidate loop.
        var fork = specDto.GetProperty("nodes").EnumerateArray()
            .Single(n => n.GetProperty("id").GetString() == "review-fork");
        fork.GetProperty("branches").GetArrayLength().ShouldBe(2);

        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/workflows/{id}");
        var graph = detail.GetProperty("graph");
        graph.GetProperty("nodes").GetArrayLength().ShouldBe(10);
        var graphFork = graph.GetProperty("nodes").EnumerateArray()
            .Single(n => n.GetProperty("id").GetString() == "review-fork");
        graphFork.GetProperty("isParallel").GetBoolean().ShouldBeTrue();
        graph.GetProperty("edges").EnumerateArray().Count(e =>
            e.GetProperty("from").GetString() == "review-fork").ShouldBe(2);
        graph.GetProperty("edges").EnumerateArray().Count(e =>
            e.GetProperty("to").GetString() == "consolidate").ShouldBe(2);
        graph.GetProperty("edges").EnumerateArray().Any(e =>
            e.GetProperty("isLoop").GetBoolean()
            && e.GetProperty("from").GetString() == "consolidate"
            && e.GetProperty("to").GetString() == "implementer").ShouldBeTrue();
    }

    [Fact]
    public async Task GithubBacklog_RequiresOwnerRepoProjectKey()
    {
        var client = this.factory.CreateClient();
        var create = await client.PostAsJsonAsync("/api/projects", new { name = $"P {Guid.NewGuid():N}", description = "" });
        var project = await create.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = project.GetProperty("id").GetGuid();

        var bad = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "GitHub backlog",
            sourceType = "github",
        });
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var good = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "GitHub backlog",
            sourceType = "github",
            projectKey = "2-Solution/AgentFlowCode",
            tokenEnvVar = "GITHUB_TOKEN",
        });
        good.StatusCode.ShouldBe(HttpStatusCode.Created);
        var backlog = await good.Content.ReadFromJsonAsync<JsonElement>();
        backlog.GetProperty("projectKey").GetString().ShouldBe("2-Solution/AgentFlowCode");
    }
}
