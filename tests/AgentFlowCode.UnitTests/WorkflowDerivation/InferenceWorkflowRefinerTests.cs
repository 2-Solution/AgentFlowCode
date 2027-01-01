namespace AgentFlowCode.UnitTests.WorkflowDerivation;

using System.Net;
using System.Text;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowDerivation;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.UnitTests.TestDoubles;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the optional LLM refinement pass (ADR 0020): with no inference
/// system configured it never calls the endpoint and keeps the heuristic
/// draft; with a configured system it applies a valid refined answer and
/// degrades to the heuristic draft on invalid output.
/// </summary>
public sealed class InferenceWorkflowRefinerTests
{
    private static readonly WorkflowSpec Draft = new(
        "draft", "Draft", "d", "OnTaskCreated", null,
        [new WorkflowNodeSpec("a", "A", "a", "architect", "stub", null, null)]);

    [Fact]
    public async Task RefineAsync_WithoutConfiguredInferenceSystem_MakesNoCall()
    {
        var clients = Substitute.For<IInferenceClientFactory>();
        var refiner = new InferenceWorkflowRefiner(new EmptyInferenceRegistry(), clients);

        var result = await refiner.RefineAsync(Draft, []);

        result.ShouldBeNull();
        clients.DidNotReceive().Create(Arg.Any<InferenceSystem>());
    }

    [Fact]
    public async Task RefineAsync_WithConfiguredSystem_AppliesValidAnswer()
    {
        const string yaml = """
            kind: Workflow
            id: refined
            title: Refined workflow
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
              - kind: InvokeAgent
                id: reviewer
                title: Reviewer
                agent:
                  name: reviewer
                  role: reviewer
                  harness: stub
            """;
        var clients = new FakeInferenceClientFactory(new ChatHandler(ChatCompletion(yaml)));
        var refiner = new InferenceWorkflowRefiner(new DefaultInferenceRegistry(), clients);

        var result = await refiner.RefineAsync(Draft, [new WorkflowDerivationReportEntry("f", "skill", "strong", null, null, null)]);

        result.ShouldNotBeNull();
        result.Spec.Id.ShouldBe("refined");
        result.Spec.Nodes.Count.ShouldBe(2);
        result.Note.ShouldContain("local-llm");
        clients.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task RefineAsync_WithInvalidAnswer_DegradesToNull()
    {
        var clients = new FakeInferenceClientFactory(new ChatHandler(ChatCompletion("this is not yaml: [")));
        var refiner = new InferenceWorkflowRefiner(new DefaultInferenceRegistry(), clients);

        var result = await refiner.RefineAsync(Draft, []);

        result.ShouldBeNull();
    }

    [Fact]
    public async Task RefineAsync_WithFencedAnswer_StripsTheFences()
    {
        const string yaml = """
            kind: Workflow
            id: refined
            title: Refined
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: a
                title: A
                agent:
                  name: a
                  role: a
                  harness: stub
            """;
        var clients = new FakeInferenceClientFactory(new ChatHandler(ChatCompletion($"```yaml\n{yaml}\n```")));
        var refiner = new InferenceWorkflowRefiner(new DefaultInferenceRegistry(), clients);

        var result = await refiner.RefineAsync(Draft, []);

        result.ShouldNotBeNull();
        result.Spec.Id.ShouldBe("refined");
    }

    [Fact]
    public async Task RefineAsync_RequestCarriesAGenerousMaxTokensBudget()
    {
        // Reasoning models spend completion tokens on hidden reasoning and
        // return an empty content otherwise (issue 6 follow-up, 2027-01-01):
        // the request must carry an explicit max_tokens budget.
        string? captured = null;
        var clients = new FakeInferenceClientFactory(new CapturingHandler(
            body => captured = body, ChatCompletion("this is not yaml: [")));
        var refiner = new InferenceWorkflowRefiner(new DefaultInferenceRegistry(), clients);

        await refiner.RefineAsync(Draft, []);

        captured.ShouldNotBeNull();
        captured.ShouldContain("\"max_tokens\":4096");
    }

    [Fact]
    public async Task RefineAsync_WithApiKeyEnvVar_SendsBearerHeaderFromTheEnvironment()
    {
        // ADR 0012: the key lives in the env var NAMED by the system row.
        Environment.SetEnvironmentVariable("AF_TEST_REFINER_KEY", "test-key-value");
        try
        {
            var clients = new FakeInferenceClientFactory(new HeaderHandler(
                header => header.ShouldStartWith("Bearer "),
                ChatCompletion("this is not yaml: [")));
            var refiner = new InferenceWorkflowRefiner(
                new DefaultInferenceRegistry("AF_TEST_REFINER_KEY"), clients);

            await refiner.RefineAsync(Draft, []);

            clients.Calls.ShouldBe(1);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AF_TEST_REFINER_KEY", null);
        }
    }

    [Fact]
    public async Task RefineAsync_WithMissingApiKeyEnvVar_DegradesToNullWithoutACall()
    {
        Environment.SetEnvironmentVariable("AF_TEST_REFINER_MISSING", null);
        var clients = new FakeInferenceClientFactory(new ChatHandler(ChatCompletion("x")));
        var refiner = new InferenceWorkflowRefiner(
            new DefaultInferenceRegistry("AF_TEST_REFINER_MISSING"), clients);

        var result = await refiner.RefineAsync(Draft, []);

        result.ShouldBeNull();
    }

    private static string ChatCompletion(string content)
    {
        var payload = new
        {
            choices = new[] { new { message = new { role = "assistant", content } } },
        };
        return System.Text.Json.JsonSerializer.Serialize(payload);
    }

    /// <summary>Registry with one default system pointing at a local endpoint.</summary>
    private sealed class DefaultInferenceRegistry : IInferenceSystemRegistry
    {
        private readonly InferenceSystem system;

        public DefaultInferenceRegistry(string? apiKeyEnvVar = null)
        {
            this.system = new InferenceSystem
            {
                Name = "local-llm",
                BaseUrl = "http://localhost:9999/v1",
                DefaultModel = "test-model",
                ApiKeyEnvVar = apiKeyEnvVar,
                IsDefault = true,
            };
        }

        public Task<IReadOnlyDictionary<string, InferenceSystem>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, InferenceSystem>>(
                new Dictionary<string, InferenceSystem> { [this.system.Name] = this.system });

        public Task<InferenceSystem?> GetDefaultAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<InferenceSystem?>(this.system);
    }

    /// <summary>Client factory over a fake message handler that answers chat completions.</summary>
    private sealed class FakeInferenceClientFactory(HttpMessageHandler handler) : IInferenceClientFactory
    {
        public int Calls { get; private set; }

        public HttpClient Create(InferenceSystem system)
        {
            this.Calls++;
            return new HttpClient(handler);
        }
    }

    private sealed class ChatHandler(string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(answer);
        }
    }

    private sealed class CapturingHandler(Action<string> capture, string response) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            capture(await request.Content!.ReadAsStringAsync(cancellationToken));
            var answer = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            };
            return answer;
        }
    }

    private sealed class HeaderHandler(Action<string> assertAuth, string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            assertAuth(request.Headers.Authorization?.ToString() ?? string.Empty);
            var answer = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(answer);
        }
    }
}
