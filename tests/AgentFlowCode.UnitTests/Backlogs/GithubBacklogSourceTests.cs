namespace AgentFlowCode.UnitTests.Backlogs;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the read-only GitHub backlog source (ADR 0016): maps the open
/// issues of a repository to backlog items, skips pull requests, uses the
/// token only by environment-variable reference (ADR 0012) and reports the
/// "not connected" state when the API is unreachable.
/// </summary>
public sealed class GithubBacklogSourceTests
{
    [Fact]
    public async Task GetItems_MapsOpenIssuesToBacklogItems()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """
            [
                {"number": 2, "title": "Add export", "body": "Export the report.", "html_url": "https://github.com/acme/demo/issues/2"},
                {"number": 7, "title": "Fix crash", "body": null, "html_url": "https://github.com/acme/demo/issues/7",
                 "pull_request": {"url": "https://api.github.com/repos/acme/demo/pulls/7"}}
            ]
            """);
        var source = new GithubBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.GitHub, ProjectKey = "acme/demo" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        result.State.ShouldBe("connected");
        var item = result.Items.ShouldHaveSingleItem();
        item.ExternalId.ShouldBe("#2");
        item.Title.ShouldBe("Add export");
        item.Description.ShouldBe("Export the report.");
        item.BacklogId.ShouldBe(backlog.Id);

        handler.Request.ShouldNotBeNull();
        handler.Request!.Method.ShouldBe(HttpMethod.Get);
        handler.Request.RequestUri!.AbsolutePath.ShouldBe("/repos/acme/demo/issues");
        handler.Request.RequestUri.Query.ShouldContain("state=open");
        handler.Request.Headers.Accept.ToString().ShouldContain("application/vnd.github+json");
        handler.Request.Headers.Authorization.ShouldBeNull();
    }

    [Fact]
    public async Task GetItems_WithTokenEnvVar_SendsBearerTokenByReference()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "[]");
        var source = new GithubBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.GitHub,
            ProjectKey = "acme/demo",
            // ADR 0012: the name of the environment variable, never a value.
            TokenEnvVar = "AGENTFLOW_TEST_GITHUB_TOKEN",
        };
        Environment.SetEnvironmentVariable("AGENTFLOW_TEST_GITHUB_TOKEN", "test-token-value");
        try
        {
            await source.GetItemsAsync(backlog);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTFLOW_TEST_GITHUB_TOKEN", null);
        }

        handler.Request!.Headers.Authorization.ShouldNotBeNull();
        handler.Request.Headers.Authorization!.Scheme.ShouldBe("Bearer");
        handler.Request.Headers.Authorization.Parameter.ShouldBe("test-token-value");
    }

    [Fact]
    public async Task GetItems_WithTokenEnvVarUnset_OmitsAuthorization()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "[]");
        var source = new GithubBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.GitHub,
            ProjectKey = "acme/demo",
            TokenEnvVar = "AGENTFLOW_TEST_MISSING_TOKEN",
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        handler.Request!.Headers.Authorization.ShouldBeNull();
    }

    [Fact]
    public async Task GetItems_WithUnreachableApi_ReportsNotConnectedState()
    {
        var handler = new ThrowingHandler();
        var source = new GithubBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.GitHub, ProjectKey = "acme/demo" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("unreachable");
        result.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetItems_WithMissingRepository_ReportsHttpErrorState()
    {
        var handler = new RecordingHandler(HttpStatusCode.NotFound, """{"message": "Not Found"}""");
        var source = new GithubBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.GitHub, ProjectKey = "acme/missing" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("http_404");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("acme")]
    [InlineData("acme/demo/extra")]
    public async Task GetItems_WithBadConfiguration_ReportsMisconfigured(string? projectKey)
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "[]");
        var source = new GithubBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.GitHub, ProjectKey = projectKey };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("misconfigured");
        handler.Request.ShouldBeNull();
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri(GithubBacklogSource.DefaultApiBase) };
    }

    private sealed class RecordingHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Request = request;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("connection refused");
    }
}
