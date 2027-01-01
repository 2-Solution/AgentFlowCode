namespace AgentFlowCode.UnitTests.Execution;

using System.Net;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;
using Microsoft.Agents.AI.Workflows;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the inference-system executor: the request shape, the API key
/// from the referenced environment variable (ADR 0012) and response parsing.
/// </summary>
public sealed class InferenceAgentExecutorTests : IDisposable
{
    private readonly FakeHttpHandler handler = new();
    private readonly string envVarName = "AFC_UNIT_TEST_" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(this.envVarName, null);
    }

    [Fact]
    public async Task Execute_SendsChatCompletionRequestAndReturnsContent()
    {
        Environment.SetEnvironmentVariable(this.envVarName, "unit-test-key");
        this.handler.ResponseJson = """{"choices":[{"message":{"content":"the answer"}}]}""";
        var executor = this.CreateExecutor();

        var result = await executor.HandleAsync(new FlowMessage("test", "do the thing"), NullContext(), default);

        result.Content.ShouldBe("the answer");
        this.handler.Request.ShouldNotBeNull();
        this.handler.Request!.Method.ShouldBe(HttpMethod.Post);
        this.handler.Request.RequestUri!.ToString().ShouldBe("http://inference.local/v1/chat/completions");
        this.handler.Request.Headers.Authorization!.ToString().ShouldBe("Bearer unit-test-key");

        using var body = JsonDocument.Parse(this.handler.CapturedBody);
        body.RootElement.GetProperty("model").GetString().ShouldBe("unit-model");
        var messages = body.RootElement.GetProperty("messages").EnumerateArray().ToList();
        messages.Count.ShouldBe(2);
        messages[0].GetProperty("role").GetString().ShouldBe("system");
        messages[0].GetProperty("content").GetString().ShouldContain("implementer");
        messages[1].GetProperty("role").GetString().ShouldBe("user");
        messages[1].GetProperty("content").GetString().ShouldBe("do the thing");
    }

    [Fact]
    public async Task Execute_WithoutEnvVariableSet_Throws()
    {
        var executor = this.CreateExecutor();

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            async () => await executor.HandleAsync(new FlowMessage("test", "x"), NullContext(), default));

        exception.Message.ShouldContain(this.envVarName);
        exception.Message.ShouldContain("not set");
    }

    [Fact]
    public async Task Execute_WithoutApiKeyEnvVar_SendsNoAuthorizationHeader()
    {
        this.handler.ResponseJson = """{"choices":[{"message":{"content":"ok"}}]}""";
        var executor = new InferenceAgentExecutor(
            "n1", "implementer", "openai-compatible", CreateSystem(apiKeyEnvVar: null),
            new HttpClient(this.handler) { BaseAddress = new Uri("http://inference.local/v1") });

        var result = await executor.HandleAsync(new FlowMessage("test", "x"), NullContext(), default);

        result.Content.ShouldBe("ok");
        this.handler.Request!.Headers.Authorization.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_WhenEndpointFails_Throws()
    {
        Environment.SetEnvironmentVariable(this.envVarName, "unit-test-key");
        this.handler.StatusCode = HttpStatusCode.BadGateway;
        var executor = this.CreateExecutor();

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            async () => await executor.HandleAsync(new FlowMessage("test", "x"), NullContext(), default));

        exception.Message.ShouldContain("502");
    }

    [Fact]
    public async Task Execute_WhenResponseHasNoContent_Throws()
    {
        Environment.SetEnvironmentVariable(this.envVarName, "unit-test-key");
        this.handler.ResponseJson = """{"choices":[]}""";
        var executor = this.CreateExecutor();

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            async () => await executor.HandleAsync(new FlowMessage("test", "x"), NullContext(), default));

        exception.Message.ShouldContain("no message content");
    }

    private InferenceAgentExecutor CreateExecutor() => new(
        "n1", "implementer", "openai-compatible", CreateSystem(this.envVarName),
        new HttpClient(this.handler) { BaseAddress = new Uri("http://inference.local/v1") });

    private InferenceSystem CreateSystem(string? apiKeyEnvVar) => new()
    {
        Name = "unit-system",
        Type = "openai-compatible",
        BaseUrl = "http://inference.local/v1",
        DefaultModel = "unit-model",
        ApiKeyEnvVar = apiKeyEnvVar,
    };

    private static IWorkflowContext NullContext() => Substitute.For<IWorkflowContext>();

    /// <summary>HttpMessageHandler fake that records the request and answers with a fixed payload.</summary>
    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string CapturedBody { get; private set; } = string.Empty;

        public string? ResponseJson { get; set; }

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Request = request;
            this.CapturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            var response = new HttpResponseMessage(this.StatusCode)
            {
                Content = new StringContent(this.ResponseJson ?? "{}", Encoding.UTF8, "application/json"),
            };
            return response;
        }
    }
}