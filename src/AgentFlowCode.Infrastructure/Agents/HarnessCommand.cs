namespace AgentFlowCode.Infrastructure.Agents;

using System.Text.Json;
using AgentFlowCode.Application.Execution;

/// <summary>
/// The command line of each coding agent and how to read its answer. Each
/// runs headless, without asking, in its own sandbox: it may write in the
/// worktree only, and not at all when it reviews.
/// </summary>
internal sealed record HarnessCommand(IReadOnlyList<string> Arguments, string? StandardInput, Func<string, string> ReadAnswer)
{
    /// <summary>Settings the program takes from its environment; never a secret.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>Variables of the program that take the value of a variable of ours, or a filler when that is null.</summary>
    public IReadOnlyDictionary<string, string?> Secrets { get; init; } = new Dictionary<string, string?>();

    private const string ClaudeSandbox =
        """{"sandbox":{"enabled":true,"failIfUnavailable":true,"autoAllowBashIfSandboxed":true,"allowUnsandboxedCommands":false}}""";

    /// <param name="contained">
    /// True in the container of the agents, which is the sandbox itself (ADR
    /// 0038): the sandbox of the program cannot start there.
    /// </param>
    /// <param name="extra">Arguments from the configuration.</param>
    /// <param name="server">Own model endpoint in place of the account of the maker.</param>
    public static HarnessCommand For(CodingStep step, string? model, bool contained = false, IReadOnlyList<string>? extra = null, OwnServer? server = null, string? tools = null) => step.Harness.ToLowerInvariant() switch
    {
        CodingHarness.Claude => new(
            [
                "-p", "--output-format", "json", "--strict-mcp-config", .. tools is null ? Array.Empty<string>() : ["--mcp-config", ServersJson(tools)],
                .. contained ? new[] { "--no-session-persistence" } : ["--settings", ClaudeSandbox], // Runs share the home there.
                .. new[] { contained && step.MayUseShell ? "Bash" : null, tools is null ? null : $"mcp__{ToolDialog.ServerName}" }.OfType<string>().ToArray() is { Length: > 0 } allowed
                    ? ["--allowedTools", string.Join(',', allowed)] : Array.Empty<string>(),
                "--permission-mode", step.MayWrite ? "acceptEdits" : "default",
                .. Denied(step),
                .. Model("--model", model), .. extra ?? [],
            ],
            step.Prompt,
            ReadClaude)
        {
            Environment = server is null ? new Dictionary<string, string>() : new()
            {
                ["ANTHROPIC_BASE_URL"] = server.Root,
                // Side tasks would ask for models that the endpoint does not have.
                ["ANTHROPIC_DEFAULT_HAIKU_MODEL"] = model ?? string.Empty,
                ["CLAUDE_CODE_SUBAGENT_MODEL"] = model ?? string.Empty,
                ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
            },
            // Always set: otherwise it would send the sign-in of its home there.
            Secrets = Secret("ANTHROPIC_AUTH_TOKEN", server),
        },
        CodingHarness.Codex => new(
            [
                "exec", "--json", "--ephemeral", "--sandbox",
                contained ? "danger-full-access" : step.MayWrite ? "workspace-write" : "read-only",
                .. Model("--model", model), .. CodexProvider(server), .. CodexTools(tools), .. extra ?? [], "-",
            ],
            step.Prompt,
            ReadCodex),
        CodingHarness.Copilot => new(
            [
                "--silent", "--no-ask-user", .. contained ? Array.Empty<string>() : ["--sandbox"], step.MayUseShell ? "--allow-tool" : "--deny-tool", "shell",
                step.MayWrite ? "--allow-tool" : "--deny-tool", "write",
                .. tools is null ? Array.Empty<string>() : ["--allow-tool", ToolDialog.ServerName, "--additional-mcp-config", ServersJson(tools)],
                .. Model("--model", model), .. extra ?? [],
            ],
            step.Prompt, // Not on the command line, which every program in the container can read.
            output => output.Trim())
        {
            Environment = server is null ? new Dictionary<string, string>() : new()
            {
                ["COPILOT_PROVIDER_TYPE"] = "openai",
                ["COPILOT_PROVIDER_BASE_URL"] = server.BaseUrl,
                ["COPILOT_OFFLINE"] = "true",
            },
            Secrets = Secret("COPILOT_PROVIDER_API_KEY", server),
        },
        CodingHarness.Gemini => GeminiCommand.For(step, Model("--model", model), extra, server, tools) with { Secrets = Secret("GEMINI_API_KEY", server) },
        CodingHarness.OpenCode => OpenCodeCommand.For(step, model, extra, server, tools),
        _ => throw new InvalidOperationException($"Unknown coding agent '{step.Harness}'."),
    };

    private static Dictionary<string, string?> Secret(string name, OwnServer? server) => server is null ? [] : new() { [name] = server.KeyVariable };

    /// <summary>It reads the key from our variable itself. The values are TOML, whose strings are those of JSON.</summary>
    private static string[] CodexProvider(OwnServer? server) => server is null ? [] :
    [
        "-c", "model_provider=\"own\"", "-c", "model_providers.own.name=\"own\"", "-c", "model_providers.own.wire_api=\"responses\"",
        "-c", $"model_providers.own.base_url={JsonSerializer.Serialize(server.BaseUrl)}",
        .. string.IsNullOrWhiteSpace(server.KeyVariable) ? Array.Empty<string>() : ["-c", $"model_providers.own.env_key={JsonSerializer.Serialize(server.KeyVariable)}"],
    ];

    /// <summary>The key stays out of the command line, where others could read it: the program takes it from its environment.</summary>
    private static string ServersJson(string url) => new System.Text.Json.Nodes.JsonObject
    {
        ["mcpServers"] = new System.Text.Json.Nodes.JsonObject
        {
            [ToolDialog.ServerName] = new System.Text.Json.Nodes.JsonObject
            {
                ["type"] = "http", ["url"] = url, ["headers"] = new System.Text.Json.Nodes.JsonObject { ["Authorization"] = $"Bearer ${{{ToolGateway.KeyVariable}}}" },
                ["tools"] = new System.Text.Json.Nodes.JsonArray("*"), // Copilot asks for it.
                ["alwaysLoad"] = true, // Claude Code would begin before the tools are there.
            },
        },
    }.ToJsonString();

    private static string[] CodexTools(string? url) => url is null ? [] :
    [
        "-c", $"mcp_servers.{ToolDialog.ServerName}.url={JsonSerializer.Serialize(url)}",
        "-c", $"mcp_servers.{ToolDialog.ServerName}.bearer_token_env_var=\"{ToolGateway.KeyVariable}\"",
        "-c", $"mcp_servers.{ToolDialog.ServerName}.default_tools_approval_mode=\"approve\"",
    ];

    private static string[] Denied(CodingStep step)
    {
        var tools = string.Join(',', new[] { step.MayWrite ? null : "Edit,Write,NotebookEdit", step.MayUseShell ? null : "Bash" }.Where(t => t is not null));
        return tools.Length == 0 ? [] : ["--disallowedTools", tools];
    }

    private static string[] Model(string flag, string? model) => string.IsNullOrWhiteSpace(model) ? [] : [flag, model];

    private static string ReadClaude(string output)
    {
        using var result = JsonDocument.Parse(output);
        var text = result.RootElement.TryGetProperty("result", out var value) ? value.GetString() ?? string.Empty : string.Empty;
        return result.RootElement.TryGetProperty("is_error", out var error) && error.GetBoolean()
            ? throw new InvalidOperationException($"Claude Code reported an error: {text}")
            : text;
    }

    /// <summary>One JSON event per line; the last message of the agent is the answer.</summary>
    private static string ReadCodex(string output)
    {
        var answer = string.Empty;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l.StartsWith('{')))
        {
            using var entry = JsonDocument.Parse(line);
            if (entry.RootElement.TryGetProperty("item", out var item)
                && item.TryGetProperty("type", out var type) && type.GetString() == "agent_message"
                && item.TryGetProperty("text", out var text))
            {
                answer = text.GetString() ?? string.Empty;
            }
        }

        return answer;
    }
}
