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

    private const string ClaudeSandbox =
        """{"sandbox":{"enabled":true,"failIfUnavailable":true,"autoAllowBashIfSandboxed":true,"allowUnsandboxedCommands":false}}""";

    /// <param name="contained">
    /// True in the container of the agents, which is the sandbox itself (ADR
    /// 0038): the sandbox of the program cannot start there.
    /// </param>
    /// <param name="extra">Arguments from the configuration.</param>
    /// <param name="server">Own model server, for OpenCode only.</param>
    public static HarnessCommand For(CodingStep step, string? model, bool contained = false, IReadOnlyList<string>? extra = null, OwnServer? server = null) => step.Harness.ToLowerInvariant() switch
    {
        CodingHarness.Claude => new(
            [
                "-p", "--output-format", "json", "--strict-mcp-config",
                .. contained ? new[] { "--no-session-persistence" } : ["--settings", ClaudeSandbox], // Runs share the home there.
                .. contained && step.MayUseShell ? ["--allowedTools", "Bash"] : Array.Empty<string>(),
                "--permission-mode", step.MayWrite ? "acceptEdits" : "default",
                .. Denied(step),
                .. Model("--model", model), .. extra ?? [],
            ],
            step.Prompt,
            ReadClaude),
        CodingHarness.Codex => new(
            [
                "exec", "--json", "--ephemeral", "--sandbox",
                contained ? "danger-full-access" : step.MayWrite ? "workspace-write" : "read-only",
                .. Model("--model", model), .. extra ?? [], "-",
            ],
            step.Prompt,
            ReadCodex),
        CodingHarness.Copilot => new(
            [
                "-p", step.Prompt, "--silent", "--no-ask-user", .. contained ? Array.Empty<string>() : ["--sandbox"], step.MayUseShell ? "--allow-tool" : "--deny-tool", "shell",
                step.MayWrite ? "--allow-tool" : "--deny-tool", "write",
                .. Model("--model", model), .. extra ?? [],
            ],
            null,
            output => output.Trim()),
        CodingHarness.Gemini => GeminiCommand.For(step, Model("--model", model), extra),
        CodingHarness.OpenCode => OpenCodeCommand.For(step, model, extra, server),
        _ => throw new InvalidOperationException($"Unknown coding agent '{step.Harness}'."),
    };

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
