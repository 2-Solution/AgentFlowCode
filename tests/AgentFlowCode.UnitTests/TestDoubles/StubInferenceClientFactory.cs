namespace AgentFlowCode.UnitTests.TestDoubles;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;

/// <summary>
/// Client factory for unit tests; stub-harness workflows never call it, so a
/// plain HttpClient without a reachable endpoint is good enough here.
/// </summary>
public sealed class StubInferenceClientFactory : IInferenceClientFactory
{
    public HttpClient Create(InferenceSystem system) => new();
}
