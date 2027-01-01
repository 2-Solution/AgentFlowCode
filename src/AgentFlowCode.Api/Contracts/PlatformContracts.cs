namespace AgentFlowCode.Api.Contracts;

/// <param name="Problem">Why the agent cannot run on this server.</param>
/// <param name="SignedInBy">"subscription", "API key", or null.</param>
/// <param name="Access">"subscription", "apiKey" or "endpoint"; null when nobody set it up.</param>
/// <param name="Ways">Accesses the server has for it.</param>
public sealed record AgentSignInDto(
    string Harness, string? Problem, string? SignedInBy, IReadOnlyList<string>? Ways = null,
    string? Access = null, Guid? EndpointId = null, string? Endpoint = null, string? EndpointUrl = null, string? Model = null)
{
    /// <summary>It has access to a model, or somebody chose one.</summary>
    public bool IsSetUp => this.SignedInBy is not null || this.Access is not null;
}

public sealed record SaveAgentAccessRequest(string? Access, Guid? EndpointId, string? Model);

/// <summary>Whether a model endpoint answers, and with which models.</summary>
/// <param name="Interfaces">What it speaks: chat, responses, messages, gemini; null when unknown.</param>
public sealed record InferenceStateDto(bool IsReachable, int Milliseconds, IReadOnlyList<string> Models, string? Problem, IReadOnlyList<string>? Interfaces = null);
