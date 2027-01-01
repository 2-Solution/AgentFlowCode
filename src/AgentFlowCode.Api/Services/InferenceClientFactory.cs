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
    public HttpClient Create(InferenceSystem system)
    {
        var client = httpClientFactory.CreateClient("Inference");
        client.BaseAddress = new Uri(system.BaseUrl, UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(120);
        return client;
    }
}
