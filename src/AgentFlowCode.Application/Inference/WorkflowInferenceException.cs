namespace AgentFlowCode.Application.Inference;

/// <summary>
/// Thrown when a workflow node with a real agent harness cannot be bound to
/// an inference server (no binding declared or the named system is not
/// registered). Fails the run start before any node executes.
/// </summary>
public sealed class WorkflowInferenceException(string message) : Exception(message);
