namespace AgentFlowCode.Web.Services;

/// <param name="Agents">The coding agents that speak it.</param>
public sealed record WireFormat(string Key, string Name, string Path, IReadOnlyList<string> Agents);

/// <summary>The interfaces a model endpoint can offer, and who needs which (ADR 0053).</summary>
public static class WireFormats
{
    public static IReadOnlyList<WireFormat> All { get; } =
    [
        new("chat", "Chat Completions", "/v1/chat/completions", ["copilot", "opencode"]),
        new("responses", "Responses", "/v1/responses", ["codex"]),
        new("messages", "Messages", "/v1/messages", ["claude"]),
        new("gemini", "generateContent", "/v1beta/models", ["gemini"]),
    ];

    public static WireFormat Of(string agent) => All.First(w => w.Agents.Contains(agent));
}
