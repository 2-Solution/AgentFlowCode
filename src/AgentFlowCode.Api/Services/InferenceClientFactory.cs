namespace AgentFlowCode.Api.Services;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;

/// <summary>
/// Application-side <see cref="IInferenceClientFactory"/> backed by
/// <c>IHttpClientFactory</c>: one pooled handler, a fresh client per workflow
/// build with the inference system's base URL.
/// </summary>
public sealed class InferenceClientFactory(IHttpClientFactory httpClientFactory) : IInferenceClientFactory
{
    /// <summary>A long answer of a local model takes minutes; 120 seconds ended whole runs (issue #25).</summary>
    private static readonly TimeSpan StepTimeout = TimeSpan.FromMinutes(15);

    public HttpClient Create(InferenceSystem system)
    {
        var client = httpClientFactory.CreateClient("Inference");
        client.BaseAddress = new Uri(system.BaseUrl, UriKind.Absolute);
        client.Timeout = StepTimeout;
        return client;
    }
}
