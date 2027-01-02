namespace AgentFlowCode.Infrastructure.Agents;

using System.Text.Json;
using AgentFlowCode.Application.Execution;

/// <summary>
/// Gemini CLI (ADR 0049). It asks a policy before every tool: all are denied,
/// then those of the step allowed. Settings and policies belong to root, so a
/// repository or an earlier step cannot loosen them.
/// </summary>
internal static class GeminiCommand
{
    /// <summary>From docker/agents/gemini; the program takes them only from a directory of root.</summary>
    internal const string Directory = "/usr/local/share/agentflowcode/gemini";

    private const string KeyVariable = "GEMINI_API_KEY";

    public static HarnessCommand For(CodingStep step, string[] model, IReadOnlyList<string>? extra, OwnServer? server = null, string? tools = null) => new(
        [
            "--output-format", "json", "--skip-trust", "--extensions", "none", "--allowed-mcp-server-names", tools is null ? "agentflowcode-none" : ToolDialog.ServerName,
            "--admin-policy", $"{Directory}/base.toml",
            .. step.MayWrite ? ["--admin-policy", $"{Directory}/write.toml"] : Array.Empty<string>(),
            .. tools is null ? Array.Empty<string>() : ["--admin-policy", $"{Directory}/tools.toml"],
            .. step.MayUseShell ? ["--admin-policy", $"{Directory}/shell.toml"] : Array.Empty<string>(),
            .. model, .. extra ?? [],
        ],
        step.Prompt,
        ReadAnswer)
    {
        Environment = new Dictionary<string, string>(server is null ? [] : [new("GOOGLE_GEMINI_BASE_URL", server.Root)])
        {
            ["AGENTFLOW_TOOLS_URL"] = tools ?? "http://127.0.0.1:9/none",
            ["GEMINI_CLI_SYSTEM_SETTINGS_PATH"] = $"{Directory}/settings.json",
            // Read by settings.json: a key goes before a subscription.
            ["AGENTFLOW_GEMINI_AUTH"] = server is null && string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(KeyVariable)) ? "oauth-personal" : "gemini-api-key",
        },
    };

    public static string? WhyUnavailable(bool contained) =>
        !contained ? "Gemini CLI runs only in the container of the agents, where its settings belong to root."
        : !File.Exists($"{Directory}/base.toml") ? $"its policies are missing in '{Directory}'."
        : null;

    private static string ReadAnswer(string output)
    {
        using var result = JsonDocument.Parse(output[Math.Max(output.IndexOf('{', StringComparison.Ordinal), 0)..]);
        return result.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
            ? throw new InvalidOperationException($"Gemini CLI reported an error: {(error.TryGetProperty("message", out var message) ? message.GetString() : error.GetRawText())}")
            : result.RootElement.TryGetProperty("response", out var response) ? response.GetString() ?? string.Empty : string.Empty;
    }
}
