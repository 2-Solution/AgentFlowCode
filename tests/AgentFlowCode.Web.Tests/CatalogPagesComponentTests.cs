namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>
/// Happy-path tests of the catalog pages against a fake HTTP backend
/// (ApiClient over a stubbed HttpMessageHandler).
/// </summary>
public sealed class CatalogPagesComponentTests : IDisposable
{
    private readonly FakeCatalogHttpHandler handler = new();

    [Fact]
    public void WorkflowsList_ShowsCatalogEntries()
    {
        this.handler.Responses["api/workflows"] =
            """
            [
                {"id": "00000000-0000-0000-0000-000000000001", "name": "Catalog test", "description": "desc", "version": "1.0", "workflowId": "catalog-test", "title": "Catalog Test", "createdAt": "2027-01-01T10:00:00Z", "updatedAt": "2027-01-01T10:00:00Z"}
            ]
            """;

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));

        var cut = context.Render<Workflows>();

        cut.FindAll("table.af-table tbody tr").Count.ShouldBe(1);
        cut.Markup.ShouldContain("Catalog test");
        cut.Markup.ShouldContain("1.0");
    }

    [Fact]
    public void InferenceSystems_ShowsRegistryEntries()
    {
        this.handler.Responses["api/inference-systems"] =
            """
            [
                {"id": "00000000-0000-0000-0000-000000000002", "name": "local-aipc", "type": "openai-compatible", "baseUrl": "http://localhost/v1", "defaultModel": "qwen3", "models": ["qwen3"], "apiKeyEnvVar": "LOCALAI_API_KEY", "notes": null, "isDefault": true}
            ]
            """;

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));

        var cut = context.Render<InferenceSystems>();

        cut.FindAll("table.af-table tbody tr").Count.ShouldBe(1);
        cut.Markup.ShouldContain("local-aipc");
        cut.Markup.ShouldContain("LOCALAI_API_KEY");
        cut.Markup.ShouldContain("yes");
    }

    [Fact]
    public void Projects_ShowsProjectsAndDefaultCounts()
    {
        this.handler.Responses["api/projects"] =
            """
            [
                {"id": "00000000-0000-0000-0000-000000000003", "name": "Demo project", "description": "desc", "repositoryCount": 1, "backlogCount": 1, "createdAt": "2027-01-01T10:00:00Z"}
            ]
            """;

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));

        var cut = context.Render<Projects>();

        cut.FindAll("table.af-table tbody tr").Count.ShouldBe(1);
        cut.Markup.ShouldContain("Demo project");
    }

    [Fact]
    public void ProjectDetail_ShowsRepositoriesAndBacklogs()
    {
        this.handler.Responses["api/workflows"] = "[]";
        this.handler.Responses["api/projects/00000000-0000-0000-0000-000000000003"] =
            """
            {
                "id": "00000000-0000-0000-0000-000000000003",
                "name": "Demo project",
                "description": "desc",
                "createdAt": "2027-01-01T10:00:00Z",
                "repositories": [
                    {"id": "00000000-0000-0000-0000-000000000004", "name": "Demo repository", "sourceType": "LocalGit", "location": "/tmp/repo", "defaultBranch": "main", "tokenEnvVar": null}
                ],
                "backlogs": [
                    {"id": "00000000-0000-0000-0000-000000000005", "name": "Demo backlog", "sourceType": "Local", "baseUrl": null, "projectKey": null, "tokenEnvVar": null, "repositoryIds": ["00000000-0000-0000-0000-000000000004"]}
                ]
            }
            """;

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));

        var cut = context.Render<ProjectDetail>(parameters => parameters
            .Add(p => p.Id, Guid.Parse("00000000-0000-0000-0000-000000000003")));

        cut.Markup.ShouldContain("Demo repository");
        cut.Markup.ShouldContain("Demo backlog");
        cut.Markup.ShouldContain("LocalGit");
    }

    [Fact]
    public void ProjectDetail_ShowsRepositoryDirectoryPickerForLocalGit()
    {
        // Regression (issue #2, ADR 0015): localGit repositories pick the
        // location from the server's directory listing instead of free text.
        // Issue #7: the create form is hidden until "New repository" is clicked.
        this.handler.Responses["api/workflows"] = "[]";
        this.handler.Responses["api/filesystem/directories"] =
            """{"path": "", "directories": [{"name": "AgentFlowCode", "relativePath": "AgentFlowCode"}]}""";
        this.handler.Responses["api/projects/00000000-0000-0000-0000-000000000003"] =
            """
            {
                "id": "00000000-0000-0000-0000-000000000003",
                "name": "Demo project",
                "description": "desc",
                "createdAt": "2027-01-01T10:00:00Z",
                "repositories": [],
                "backlogs": []
            }
            """;

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler) { BaseAddress = new Uri("http://localhost/") }));

        var cut = context.Render<ProjectDetail>(parameters => parameters
            .Add(p => p.Id, Guid.Parse("00000000-0000-0000-0000-000000000003")));

        cut.Markup.ShouldNotContain("directory-picker");
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "New repository").Click();
        cut.Markup.ShouldContain("directory-picker");
        cut.Markup.ShouldContain("AgentFlowCode");
        cut.Markup.ShouldContain("Use this directory");
    }

    public void Dispose()
    {
        this.handler.Dispose();
    }

    /// <summary>Serves fixed JSON bodies for the GET requests the pages make.</summary>
    private sealed class FakeCatalogHttpHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (this.Responses.TryGetValue(path, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}