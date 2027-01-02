namespace AgentFlowCode.Infrastructure.Agents;

using System.Text.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;

/// <summary>A model server with the interface of OpenAI, such as LocalAI.</summary>
/// <param name="KeyVariable">NAME of the variable with its key.</param>
internal sealed record OwnServer(string BaseUrl, string? KeyVariable)
{
    /// <summary>The address without the version, which Claude Code adds itself.</summary>
    public string Root => this.BaseUrl.EndsWith("/v1", StringComparison.Ordinal) ? this.BaseUrl[..^3] : this.BaseUrl;
}

/// <summary>
/// OpenCode (ADR 0049). Everything comes in its environment: tools denied
/// unless the step has them, and only the provider of the chosen model. Left
/// alone it would take a free model hosted by its makers.
/// </summary>
internal static class OpenCodeCommand
{
    private const string Own = "own";
    private static readonly string[] Reading = ["read", "glob", "grep", "list", "todowrite"];
    private static readonly JsonDocumentOptions Relaxed = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static HarnessCommand For(CodingStep step, string? model, IReadOnlyList<string>? extra, OwnServer? server, string? tools = null)
    {
        var name = server is null ? model?.Trim() : $"{Own}/{model?.Trim()}";
        return new(
            ["run", "--format", "json", "--pure", "--agent", "build", .. name is null ? Array.Empty<string>() : ["--model", name], .. extra ?? []],
            step.Prompt,
            ReadAnswer)
        {
            Environment = new Dictionary<string, string>
            {
                ["OPENCODE_CONFIG_CONTENT"] = Settings(step, name ?? string.Empty, server, tools).ToJsonString(),
                // Settings of the repository could start programs; AGENTS.md is named below.
                ["OPENCODE_DISABLE_PROJECT_CONFIG"] = "1",
                ["OPENCODE_DISABLE_MODELS_FETCH"] = "1",
                ["OPENCODE_DISABLE_LSP_DOWNLOAD"] = "1",
            },
        };
    }

    public static string? WhyUnavailable(HarnessOptions options) =>
        string.IsNullOrWhiteSpace(options.Model) ? "no model is chosen: set one on the page AI."
        : string.IsNullOrWhiteSpace(options.BaseUrl) && !options.Model.Trim().Trim('/').Contains('/', StringComparison.Ordinal)
            ? $"the model '{options.Model}' needs its provider in front, such as anthropic/{options.Model}, or one of your endpoints."
        : null;

    /// <summary>
    /// The plugin of a repository that OpenCode would run at its start, or
    /// null. No switch of version 1.19 turns that off, and it would be a way
    /// to run programs for a step that may not.
    /// </summary>
    public static string? PluginIn(string worktree)
    {
        var inner = Path.Combine(worktree, ".opencode");

        // Throws when we may not look: "not found" has to mean that nothing is there.
        _ = Directory.GetFileSystemEntries(worktree);
        if (Path.Exists(inner))
        {
            _ = Directory.GetFileSystemEntries(inner);
        }

        return new[] { "plugin", "plugins" }.Select(d => Path.Combine(inner, d)).FirstOrDefault(Path.Exists)
            ?? new[] { worktree, inner }.SelectMany(d => new[] { "opencode.json", "opencode.jsonc" }.Select(f => Path.Combine(d, f)))
                .FirstOrDefault(f => File.Exists(f) && NamesPlugins(f));
    }

    private static bool NamesPlugins(string file)
    {
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(file), Relaxed);
            return settings.RootElement.ValueKind == JsonValueKind.Object
                && settings.RootElement.EnumerateObject().Any(p => p.Name is "plugin" or "plugins");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return true; // Not readable for us says nothing about OpenCode.
        }
    }

    private static JsonObject Settings(CodingStep step, string model, OwnServer? server, string? tools)
    {
        var provider = model.Split('/')[0];
        var settings = new JsonObject
        {
            ["share"] = "disabled",
            ["autoupdate"] = false,
            ["enabled_providers"] = new JsonArray(provider),
            ["disabled_providers"] = provider == "opencode" ? [] : new JsonArray("opencode"),
            ["small_model"] = model,
            ["instructions"] = new JsonArray(Path.Combine(step.Worktree.Path, "AGENTS.md"), Path.Combine(step.Worktree.Path, "CLAUDE.md")),
            ["permission"] = Permissions(step, tools),
            // Settings of an agent go before the general ones.
            ["agent"] = new JsonObject { ["build"] = new JsonObject { ["permission"] = Permissions(step, tools) } },
        };
        if (tools is not null)
        {
            settings["mcp"] = new JsonObject
            {
                [ToolDialog.ServerName] = new JsonObject
                {
                    ["type"] = "remote", ["url"] = tools, ["enabled"] = true, ["oauth"] = false,
                    ["headers"] = new JsonObject { ["Authorization"] = $"Bearer {{env:{ToolGateway.KeyVariable}}}" },
                },
            };
        }

        if (server is not null)
        {
            var options = new JsonObject { ["baseURL"] = server.BaseUrl.Trim() };
            if (!string.IsNullOrWhiteSpace(server.KeyVariable))
            {
                options["apiKey"] = $"{{env:{server.KeyVariable}}}";
            }

            settings["provider"] = new JsonObject
            {
                [Own] = new JsonObject
                {
                    ["npm"] = "@ai-sdk/openai-compatible",
                    ["options"] = options,
                    ["models"] = new JsonObject { [model[(Own.Length + 1)..]] = new JsonObject() },
                },
            };
        }

        return settings;
    }

    private static JsonObject Permissions(CodingStep step, string? tools)
    {
        var permissions = new JsonObject { ["*"] = "deny" }; // The last match counts.
        foreach (var tool in Reading)
        {
            permissions[tool] = "allow";
        }

        if (tools is not null)
        {
            permissions[ToolDialog.ServerName + "_*"] = "allow";
        }

        permissions["edit"] = step.MayWrite ? "allow" : "deny";
        permissions["bash"] = step.MayUseShell ? "allow" : "deny";
        return permissions;
    }

    /// <summary>One JSON event per line; the answer is the text after the last tool.</summary>
    private static string ReadAnswer(string output)
    {
        var answer = string.Empty;
        var fresh = true;
        string? problem = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l.StartsWith('{')))
        {
            using var entry = JsonDocument.Parse(line);
            switch (entry.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null)
            {
                case "step_start":
                    fresh = true;
                    break;
                case "text" when entry.RootElement.TryGetProperty("part", out var part) && part.TryGetProperty("text", out var text):
                    answer = fresh ? text.GetString() ?? string.Empty : $"{answer}\n{text.GetString()}";
                    fresh = false;
                    problem = null;
                    break;
                case "error":
                    problem = entry.RootElement.TryGetProperty("error", out var error) ? error.GetRawText() : line;
                    break;
            }
        }

        return problem is null ? answer : throw new InvalidOperationException($"OpenCode reported an error: {problem}");
    }
}
