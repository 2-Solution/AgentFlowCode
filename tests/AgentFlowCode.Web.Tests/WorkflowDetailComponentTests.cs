using Microsoft.Extensions.DependencyInjection;

namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Regression tests for the workflow detail page (issue #2): a stored
/// workflow whose YAML does not convert to the structured spec must still
/// render the page (YAML editor usable) instead of crashing the whole
/// circuit — the graph section degrades to a hint.
/// </summary>
public sealed class WorkflowDetailComponentTests : IDisposable
{
    private static readonly Guid WorkflowId = Guid.Parse("00000000-0000-0000-0000-000000000010");

    private readonly StubWorkflowHttpHandler handler = new();

    [Fact]
    public void Render_WithUnparseableSpec_ShowsYamlEditorInsteadOfCrashing()
    {
        // The seeded AgentFlow default workflow used to fail the spec
        // endpoint (self-loop) and the graph was null: the page NRE'd on
        // Graph.Nodes and the YAML editor was unreachable.
        this.handler.Responses[$"api/workflows/{WorkflowId}"] = """
            {
                "id": "00000000-0000-0000-0000-000000000010",
                "name": "AgentFlow default workflow",
                "description": "desc",
                "version": "1.0",
                "yaml": "kind: Workflow\nid: agentflow-default\nactions: []",
                "workflowId": "agentflow-default",
                "title": "AgentFlow default workflow",
                "createdAt": "2027-01-01T10:00:00Z",
                "updatedAt": "2027-01-01T10:00:00Z",
                "graph": null
            }
            """;
        this.handler.ErrorResponses[$"api/workflows/{WorkflowId}/spec"] =
            """{"errors":["action 'architect'.question.loop.target 'architect' references neither an earlier action nor the action itself."]}""";

        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(new HttpClient(this.handler)
        {
            BaseAddress = new Uri("http://localhost/"),
        }));

        var cut = context.Render<WorkflowDetail>(parameters => parameters
            .Add(p => p.Id, WorkflowId));

        // The page renders and stays in the YAML editor mode.
        cut.Markup.ShouldContain("YAML editor");
        cut.Markup.ShouldContain("agentflow-default");
        cut.Markup.ShouldContain("references neither an earlier action nor the action itself");
    }

    public void Dispose() => this.handler.Dispose();

    private sealed class StubWorkflowHttpHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        public Dictionary<string, string> ErrorResponses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (this.ErrorResponses.TryGetValue(path, out var error))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(error, Encoding.UTF8, "application/json"),
                });
            }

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
