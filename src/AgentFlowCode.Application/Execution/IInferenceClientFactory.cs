namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Domain;

/// <summary>
/// Creates HTTP clients for the OpenAI-compatible endpoints of the
/// inference-system registry. Application-side port; implemented above the
/// orchestration core (HTTP client pooling is an infrastructure concern).
/// </summary>
public interface IInferenceClientFactory
{
    /// <summary>Returns a client whose base address is the system's base URL.</summary>
    HttpClient Create(InferenceSystem system);
}
