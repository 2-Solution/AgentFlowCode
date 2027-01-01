namespace AgentFlowCode.UnitTests.Backlogs;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the read-only Azure DevOps backlog source (ADR 0019): cloud
/// and Server addressing, work item mapping to the wiring vocabulary, the
/// token by environment-variable reference (ADR 0012) and the "not
/// connected" state for unreachable or misconfigured sources.
/// </summary>
public sealed class AzureDevOpsBacklogSourceTests
{
    [Fact]
    public async Task GetItems_Cloud_AddressesOrgProjectAndMapsWorkItems()
    {
        var handler = new AzureDevOpsStubHandler(
            wiqlBody: """{"workItems": [{"id": 42}, {"id": 108}]}""",
            workItemsBody: """
                {"value": [
                    {"id": 42, "fields": {"System.Title": "Add export", "System.State": "New",
                     "System.WorkItemType": "Product Backlog Item", "System.Description": "Export the report."}},
                    {"id": 108, "fields": {"System.Title": "Fix crash", "System.State": "Active",
                     "System.WorkItemType": "Bug"}}
                ]}
                """);
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.AzureDevOps, ProjectKey = "acme/demo" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        result.State.ShouldBe("connected");
        result.Items.Count.ShouldBe(2);

        var first = result.Items[0];
        first.ExternalId.ShouldBe("AB#42");
        first.ItemTypeName.ShouldBe("Story");
        first.Title.ShouldBe("Add export");
        first.Description.ShouldBe("Export the report.");
        first.BacklogId.ShouldBe(backlog.Id);
        result.Items[1].ExternalId.ShouldBe("AB#108");
        result.Items[1].ItemTypeName.ShouldBe("Bug");

        var wiql = handler.WiqlRequest.ShouldNotBeNull();
        wiql.Method.ShouldBe(HttpMethod.Post);
        wiql.RequestUri!.AbsolutePath.ShouldBe("/acme/demo/_apis/wit/wiql");
        wiql.RequestUri.Query.ShouldContain("api-version=7.1");
        var body = await wiql.Content!.ReadAsStringAsync();
        // The default JSON encoder escapes single quotes; assert on
        // quote-free fragments of the WIQL query.
        body.ShouldContain("@project");
        body.ShouldContain("System.TeamProject] = @project");
        body.ShouldContain("Microsoft.RequirementCategory");
        body.ShouldContain("ORDER BY [System.Id]");
        wiql.Headers.Accept.ToString().ShouldContain("application/json");
        wiql.Headers.Authorization.ShouldBeNull();

        var query = handler.WorkItemsRequest.ShouldNotBeNull();
        query.Method.ShouldBe(HttpMethod.Get);
        query.RequestUri!.AbsolutePath.ShouldBe("/acme/demo/_apis/wit/workitems");
        query.RequestUri.Query.ShouldContain("ids=42,108");
        query.RequestUri.Query.ShouldContain("api-version=7.1");
        query.RequestUri.Query.ShouldContain("fields=System.Id");
    }

    [Fact]
    public async Task GetItems_Cloud_WithTeam_AddressesProjectTeam()
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: """{"workItems": []}""");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            ProjectKey = "acme/demo/web team",
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        handler.WiqlRequest!.RequestUri!.AbsolutePath.ShouldBe("/acme/demo/web%20team/_apis/wit/wiql");
        handler.WorkItemsRequest.ShouldBeNull();
    }

    [Fact]
    public async Task GetItems_WithTokenEnvVar_SendsTheTokenAsBasic()
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: """{"workItems": []}""");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            ProjectKey = "acme/demo",
            // ADR 0012: the name of the environment variable, never a value.
            TokenEnvVar = "AGENTFLOW_TEST_AZDO_TOKEN",
        };
        Environment.SetEnvironmentVariable("AGENTFLOW_TEST_AZDO_TOKEN", "test-pat-value");
        try
        {
            await source.GetItemsAsync(backlog);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTFLOW_TEST_AZDO_TOKEN", null);
        }

        handler.WiqlRequest!.Headers.Authorization.ShouldNotBeNull();
        handler.WiqlRequest.Headers.Authorization!.Scheme.ShouldBe("Basic");
        handler.WiqlRequest.Headers.Authorization.Parameter.ShouldBe(Convert.ToBase64String(":test-pat-value"u8));
    }

    [Fact]
    public async Task GetItems_WithTokenEnvVarUnset_OmitsAuthorization()
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: """{"workItems": []}""");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            ProjectKey = "acme/demo",
            TokenEnvVar = "AGENTFLOW_TEST_MISSING_AZDO_TOKEN",
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        handler.WiqlRequest!.Headers.Authorization.ShouldBeNull();
    }

    [Fact]
    public async Task GetItems_ServerMode_UsesBaseUrlWithoutTeam()
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: """{"workItems": [{"id": 7}]}""");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            BaseUrl = "http://tfs.local:8080/tfs/DefaultCollection",
            ProjectKey = "Fabrikam",
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        var wiql = handler.WiqlRequest.ShouldNotBeNull();
        wiql.RequestUri!.ToString().ShouldBe(
            "http://tfs.local:8080/tfs/DefaultCollection/Fabrikam/_apis/wit/wiql?api-version=7.1");
        var query = handler.WorkItemsRequest.ShouldNotBeNull();
        query.RequestUri!.ToString().ShouldStartWith(
            "http://tfs.local:8080/tfs/DefaultCollection/Fabrikam/_apis/wit/workitems?ids=7");
    }

    [Fact]
    public async Task GetItems_ServerMode_WithTeam_AddressesProjectTeam()
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: """{"workItems": []}""");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            BaseUrl = "https://server.devops.internal/DefaultCollection/",
            ProjectKey = "Fabrikam/Web",
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeTrue();
        handler.WiqlRequest!.RequestUri!.ToString().ShouldBe(
            "https://server.devops.internal/DefaultCollection/Fabrikam/Web/_apis/wit/wiql?api-version=7.1");
    }

    [Fact]
    public async Task GetItems_WithUnauthorizedRequest_ReportsHttpErrorState()
    {
        var handler = new AzureDevOpsStubHandler(wiqlStatus: HttpStatusCode.Unauthorized);
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.AzureDevOps, ProjectKey = "acme/demo" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("http_401");
        result.Items.ShouldBeEmpty();
        handler.WorkItemsRequest.ShouldBeNull();
    }

    [Fact]
    public async Task GetItems_WithUnknownProject_ReportsHttpErrorState()
    {
        var handler = new AzureDevOpsStubHandler(wiqlStatus: HttpStatusCode.NotFound);
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.AzureDevOps, ProjectKey = "acme/missing" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("http_404");
    }

    [Fact]
    public async Task GetItems_WithUnreachableInstance_ReportsNotConnectedState()
    {
        var handler = new ThrowingHandler();
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.AzureDevOps, ProjectKey = "acme/demo" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("unreachable");
        result.Items.ShouldBeEmpty();
    }

    // Regression (live stack 01.01.2027): Azure DevOps Services answers an
    // unknown organization with an HTML error page and status 200 — reading
    // it as JSON used to crash the endpoint with a 500 instead of reporting
    // the not-connected state.
    [Fact]
    public async Task GetItems_WithNonJsonSuccessResponse_ReportsNotConnectedState()
    {
        var handler = new AzureDevOpsStubHandler(
            wiqlStatus: HttpStatusCode.OK,
            wiqlBody: "<html><body>Resource not found</body></html>");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog { Name = "b", SourceType = BacklogSourceType.AzureDevOps, ProjectKey = "acme/missing" };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("unreachable");
        result.Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("acme")]
    [InlineData("acme/demo/web/team")]
    public async Task GetItems_Cloud_WithBadConfiguration_ReportsMisconfigured(string? projectKey)
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: "{}");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            ProjectKey = projectKey,
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("misconfigured");
        result.Items.ShouldBeEmpty();
        handler.WiqlRequest.ShouldBeNull();
    }

    [Theory]
    // BaseUrl null/empty means cloud mode: a single-segment key is
    // misconfigured in either mode.
    [InlineData(null, "Fabrikam")]
    [InlineData("not a url", "Fabrikam")]
    [InlineData("ftp://tfs.local/collection", "Fabrikam")]
    [InlineData("http://tfs.local/collection", null)]
    [InlineData("http://tfs.local/collection", "")]
    [InlineData("http://tfs.local/collection", "Fabrikam/Web/Team")]
    public async Task GetItems_WithBadServerAddressOrKey_ReportsMisconfigured(string? baseUrl, string? projectKey)
    {
        var handler = new AzureDevOpsStubHandler(wiqlBody: "{}");
        var source = new AzureDevOpsBacklogSource(new StubHttpClientFactory(handler));
        var backlog = new ProjectBacklog
        {
            Name = "b",
            SourceType = BacklogSourceType.AzureDevOps,
            BaseUrl = baseUrl,
            ProjectKey = projectKey,
        };

        var result = await source.GetItemsAsync(backlog);

        result.Connected.ShouldBeFalse();
        result.State.ShouldBe("misconfigured");
        handler.WiqlRequest.ShouldBeNull();
    }

    [Theory]
    [InlineData("Bug", "Bug")]
    [InlineData("User Story", "Story")]
    [InlineData("Product Backlog Item", "Story")]
    [InlineData("Feature", "Feature")]
    [InlineData("Epic", "Epic")]
    [InlineData("Issue", "Issue")]
    [InlineData("Task", "Task")]
    [InlineData("Custom Type", "Task")]
    [InlineData(null, "Task")]
    public void MapItemTypeName_MapsOntoWiringVocabulary(string? workItemType, string expected)
    {
        AzureDevOpsBacklogSource.MapItemTypeName(workItemType).ShouldBe(expected);
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri(AzureDevOpsBacklogSource.CloudApiBase) };
    }

    /// <summary>
    /// Stub of the two Azure DevOps endpoints the connector calls: the
    /// project-scoped WiQL query and the work items batch.
    /// </summary>
    private sealed class AzureDevOpsStubHandler(
        HttpStatusCode wiqlStatus = HttpStatusCode.OK,
        string wiqlBody = "{}",
        string workItemsBody = "{}") : HttpMessageHandler
    {
        public HttpRequestMessage? WiqlRequest { get; private set; }

        public HttpRequestMessage? WorkItemsRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/wiql"))
            {
                this.WiqlRequest = request;
                return Task.FromResult(new HttpResponseMessage(wiqlStatus)
                {
                    Content = new StringContent(wiqlBody, Encoding.UTF8, "application/json"),
                });
            }

            this.WorkItemsRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(workItemsBody, Encoding.UTF8, "application/json"),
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