namespace AgentFlowCode.Api.Contracts;

/// <param name="Problem">Why the agent cannot run on this server.</param>
/// <param name="SignedInBy">"subscription", "API key", or null.</param>
/// <param name="Access">"subscription", "apiKey" or "endpoint"; null when nobody set it up.</param>
/// <param name="Blocked">Address of the inference server the list of hosts keeps away from the agents; an administrator can allow it.</param>
/// <param name="Ways">Accesses the server has for it.</param>
public sealed record AgentSignInDto(
    string Harness, string? Problem, string? SignedInBy, IReadOnlyList<string>? Ways = null,
    string? Access = null, Guid? EndpointId = null, string? Endpoint = null, string? EndpointUrl = null, string? Model = null, string? Blocked = null)
{
    /// <summary>It has access to a model, or somebody chose one.</summary>
    public bool IsSetUp => this.SignedInBy is not null || this.Access is not null;
}

/// <param name="Text">What the program says, for the person who signs in.</param>
public sealed record AgentLoginDto(bool IsRunning, string Text, IReadOnlyList<string> Links);

public sealed record AgentLoginInput(string? Text);

/// <param name="IsManaged">False where the network of the agents is set up elsewhere.</param>
/// <param name="Hosts">Addresses an administrator allowed, besides those that come with the proxy.</param>
public sealed record AgentHostsDto(bool IsManaged, IReadOnlyList<string> Hosts);

public sealed record AgentHostRequest(string? Address);

public sealed record SaveAgentAccessRequest(string? Access, Guid? EndpointId, string? Model);

/// <summary>Whether a model endpoint answers, and with which models.</summary>
/// <param name="Interfaces">What it speaks: chat, responses, messages, gemini; null when unknown.</param>
public sealed record InferenceStateDto(bool IsReachable, int Milliseconds, IReadOnlyList<string> Models, string? Problem, IReadOnlyList<string>? Interfaces = null);
