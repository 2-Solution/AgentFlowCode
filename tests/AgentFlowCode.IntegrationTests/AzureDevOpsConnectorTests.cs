namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using Xunit;

/// <summary>
/// Integration tests for the Azure DevOps connector (issue #5, ADR 0019):
/// the backlog validation for cloud and Server wiring and the azureDevOps
/// repository source type.
/// </summary>
public sealed class AzureDevOpsConnectorTests : IClassFixture<AgentFlowWebApplicationFactory>
{
    private readonly AgentFlowWebApplicationFactory factory;

    public AzureDevOpsConnectorTests(AgentFlowWebApplicationFactory factory) => this.factory = factory;

    [Theory]
    [InlineData(null)]
    [InlineData("acme")]
    [InlineData("acme/demo/web/team")]
    public async Task AzureDevOpsCloudBacklog_WithBadProjectKey_IsRejected(string? projectKey)
    {
        var client = this.factory.CreateClient();
        var projectId = await this.CreateProjectAsync(client);

        var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "Azure DevOps backlog",
            sourceType = "azureDevOps",
            projectKey,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("org/project")]
    [InlineData("org/project/team")]
    public async Task AzureDevOpsCloudBacklog_WithOrgProjectKey_IsCreated(string projectKey)
    {
        var client = this.factory.CreateClient();
        var projectId = await this.CreateProjectAsync(client);

        var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "Azure DevOps backlog",
            sourceType = "azureDevOps",
            projectKey,
            tokenEnvVar = "AZDO_PAT",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var backlog = await response.Content.ReadFromJsonAsync<JsonElement>();
        backlog.GetProperty("projectKey").GetString().ShouldBe(projectKey);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("ftp://tfs.local/collection")]
    public async Task AzureDevOpsServerBacklog_WithBadBaseUrl_IsRejected(string baseUrl)
    {
        var client = this.factory.CreateClient();
        var projectId = await this.CreateProjectAsync(client);

        var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "Azure DevOps Server backlog",
            sourceType = "azureDevOps",
            baseUrl,
            projectKey = "Fabrikam",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AzureDevOpsServerBacklog_WithoutProjectKey_IsRejected()
    {
        var client = this.factory.CreateClient();
        var projectId = await this.CreateProjectAsync(client);

        var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "Azure DevOps Server backlog",
            sourceType = "azureDevOps",
            baseUrl = "http://tfs.local:8080/DefaultCollection",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("Fabrikam")]
    [InlineData("Fabrikam/Web")]
    public async Task AzureDevOpsServerBacklog_WithBaseUrlAndProjectKey_IsCreated(string projectKey)
    {
        var client = this.factory.CreateClient();
        var projectId = await this.CreateProjectAsync(client);

        var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/backlogs", new
        {
            name = "Azure DevOps Server backlog",
            sourceType = "azureDevOps",
            baseUrl = "http://tfs.local:8080/DefaultCollection",
            projectKey,
            tokenEnvVar = "AZDO_PAT",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var backlog = await response.Content.ReadFromJsonAsync<JsonElement>();
        backlog.GetProperty("baseUrl").GetString().ShouldBe("http://tfs.local:8080/DefaultCollection");
    }

    [Fact]
    public async Task AzureDevOpsRepository_IsAcceptedWithLocationAndTokenReference()
    {
        var client = this.factory.CreateClient();
        var projectId = await this.CreateProjectAsync(client);

        var response = await client.PostAsJsonAsync($"/api/projects/{projectId}/repositories", new
        {
            name = "Azure repo",
            sourceType = "azureDevOps",
            location = "org/project/repo",
            defaultBranch = "main",
            tokenEnvVar = "AZDO_PAT",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var repository = await response.Content.ReadFromJsonAsync<JsonElement>();
        repository.GetProperty("sourceType").GetString().ShouldBe("AzureDevOps");
        repository.GetProperty("location").GetString().ShouldBe("org/project/repo");
    }

    private async Task<Guid> CreateProjectAsync(HttpClient client)
    {
        var create = await client.PostAsJsonAsync("/api/projects", new { name = $"P {Guid.NewGuid():N}", description = "" });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var project = await create.Content.ReadFromJsonAsync<JsonElement>();
        return project.GetProperty("id").GetGuid();
    }
}