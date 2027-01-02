namespace AgentFlowCode.Api.Assistant;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Makes of what an AI wants to change something a person can decide on (ADR 0052):
/// checked, and with what it does in words the system wrote and not the AI.
/// </summary>
public sealed partial class SuggestionMaker(ToolRunner runner)
{
    /// <summary>What a yes would do, or why it cannot be suggested.</summary>
    public async Task<(List<EffectLine>? Effect, string? Refusal)> MakeAsync(AppTool tool, JsonObject arguments, string token, CancellationToken cancellationToken)
    {
        if (ToolRunner.WhyRefused(tool, arguments) is { } reason)
        {
            return (null, "Refused: " + reason);
        }

        string? before = null;
        if (Text(arguments, "yaml") is { } yaml)
        {
            var check = await runner.RunAsync(AppTools.Find("check_workflow")!, new JsonObject { ["yaml"] = yaml }, token, cancellationToken);
            if (!check.Succeeded || JsonNode.Parse(check.Text)?["errors"]?.AsArray() is { Count: > 0 })
            {
                return (null, "Refused, the workflow is not valid: " + check.Text);
            }

            if (Text(arguments, "workflowId") is { } workflow)
            {
                var stored = await runner.ReadAsync($"api/workflows/{Guid.Parse(workflow)}", token, cancellationToken);
                if (!stored.Succeeded)
                {
                    return (null, Say(stored));
                }

                before = Field(stored.Text, "yaml");
            }
        }

        var (known, problem) = await runner.BeforeAsync(tool, arguments, token, cancellationToken);
        if (problem is not null)
        {
            return (null, "Refused: " + problem);
        }

        List<EffectLine> effect = [];
        var changes = 0;
        foreach (var argument in tool.Arguments.Where(a => arguments[a.Name] is not null))
        {
            var value = arguments[argument.Name]!;
            if (argument.Name == "yaml")
            {
                effect.Add(new EffectLine(before is null ? "Steps" : "What changes", before is null ? value.ToString() : Difference(before, value.ToString())));
            }
            else if (argument.Name is not ("basedOn" or "version" or "newToken" or "newPasswordWanted"))
            {
                var isId = argument.Type is "id" or "ids";
                var (label, text) = isId ? await this.NameAsync(argument.Name, value, arguments, token, cancellationToken) : (Words(argument.Name), Plain(value));
                if (label is null)
                {
                    continue;
                }

                // An id nobody can name must not hide behind a harmless title.
                if (isId && text.Length == 0)
                {
                    return (null, $"Refused: the {label.ToLowerInvariant()} does not exist.");
                }

                if (known is not null && known.TryGetPropertyValue(argument.Name, out var was) && !tool.Route.Contains($"{{{argument.Name}}}", StringComparison.Ordinal))
                {
                    var earlier = was is null ? string.Empty : isId ? (await this.NameAsync(argument.Name, was, arguments, token, cancellationToken)).Text : Plain(was);
                    if (earlier == text)
                    {
                        if (tool.Name == "set_responsible")
                        {
                            effect.Add(new EffectLine(label, text));
                        }

                        continue;
                    }

                    text = $"{(earlier.Length == 0 ? "nothing" : earlier)} \u2192 {(text.Length == 0 ? "nothing" : text)}";
                    changes++;
                }

                effect.Add(new EffectLine(label, text));
            }
        }

        if (tool.Secret?.Name(arguments, known) is { } secret)
        {
            effect.Add(new EffectLine(secret, "You enter it here. It is stored without the conversation or the AI seeing it.", true));
            changes++;
        }

        if (known is not null && changes == 0)
        {
            return (null, "Refused: it is like that already, nothing would change.");
        }

        if (tool.Method == "DELETE")
        {
            effect.Add(new EffectLine("Afterwards", "It is gone. This cannot be taken back."));
        }

        return (effect, null);
    }

    /// <summary>Where the name of an id stands: label, address, the list in the answer, and the field with the name.</summary>
    private static readonly Dictionary<string, (string Label, string Route, string? List, string Field)> Places = new()
    {
        ["projectId"] = ("Project", "api/projects", null, "name"),
        ["projectIds"] = ("Projects", "api/projects", null, "name"),
        ["workflowId"] = ("Workflow", "api/workflows", null, "name"),
        ["defaultWorkflowId"] = ("Workflow", "api/workflows", null, "name"),
        ["backlogId"] = ("Backlog", "api/projects/{projectId}", "backlogs", "name"),
        ["repositoryId"] = ("Repository", "api/projects/{projectId}", "repositories", "name"),
        ["repositoryIds"] = ("Repositories", "api/projects/{projectId}", "repositories", "name"),
        ["ruleId"] = ("Type of ticket", "api/projects/{projectId}/backlogs/{backlogId}/mappings", null, "itemTypeName"),
        ["itemId"] = ("Ticket", "api/projects/{projectId}/backlogs/{backlogId}/items/kept", null, "title"),
        ["itemIds"] = ("Tickets", "api/projects/{projectId}/backlogs/{backlogId}/items/kept", null, "title"),
        ["parentId"] = ("Part of", "api/projects/{projectId}/backlogs/{backlogId}/items/kept", null, "title"),
        ["stageId"] = ("Stage", "api/projects/{projectId}/stages", "stages", "name"),
        ["stageTypeId"] = ("Stage type", "api/stage-types", "types", "name"),
        ["typeId"] = ("Stage type", "api/stage-types", "types", "name"),
        ["connectionId"] = ("Connection", "api/connections", "connections", "name"),
        ["modelId"] = ("Inference server", "api/inference-systems", null, "name"),
        ["endpointId"] = ("Inference server", "api/inference-systems", null, "name"),
        ["userId"] = ("Person", "api/users", null, "displayName"),
        ["userIds"] = ("People", "api/responsibilities", "people", "name"),
        ["approverIds"] = ("Who may agree", "api/responsibilities", "people", "name"),
        ["helpRuleId"] = ("Rule", "api/help/rules", null, "text"),
        ["deviceId"] = ("Device", "api/devices", null, "name"),
        ["connectedWith"] = ("Connected with", "api/devices", null, "name"),
        ["questionId"] = ("Question", "api/tasks/{taskId}/runs/latest", "questions", "prompt"),
    };

    /// <summary>What an id stands for, looked up by the system: the AI could name something else. No label: not worth a line.</summary>
    private async Task<(string? Label, string Text)> NameAsync(string argument, JsonNode value, JsonObject arguments, string token, CancellationToken cancellationToken)
    {
        if (argument == "taskId")
        {
            var task = await runner.LookAsync("api/tasks/{taskId}", arguments, token, cancellationToken);
            return ("Task", task.Found?["title"]?.ToString() ?? string.Empty);
        }

        if (argument == "factId")
        {
            return ("Recorded", (await runner.LookAsync("api/facts/{factId}", arguments, token, cancellationToken)).Found?["text"]?.ToString() ?? string.Empty);
        }

        if (argument == "resourceId")
        {
            var connection = await InListAsync("api/connections", "connections", "name", value);
            return ("Connection or server", connection.Length > 0 ? connection : await InListAsync("api/inference-systems", null, "name", value));
        }

        if (!Places.TryGetValue(argument, out var place))
        {
            return (null, string.Empty);
        }

        if (value is not JsonArray several)
        {
            return (place.Label, Guid.TryParse(value.ToString(), out var id) && id == Guid.Empty ? "nothing" : await InListAsync(place.Route, place.List, place.Field, value));
        }

        var names = new List<string>();
        foreach (var one in several)
        {
            names.Add(await InListAsync(place.Route, place.List, place.Field, one!));
        }

        return (place.Label, names.Count == 0 ? "nobody and nothing" : names.Contains(string.Empty) ? string.Empty : string.Join(", ", names));

        async Task<string> InListAsync(string route, string? list, string field, JsonNode id)
        {
            var root = (await runner.LookAsync(route, arguments, token, cancellationToken)).Found;
            return ((list is null ? root : root?[list]) as JsonArray)?.FirstOrDefault(e => string.Equals(e?["id"]?.ToString(), id.ToString(), StringComparison.OrdinalIgnoreCase))?[field]?.ToString() ?? string.Empty;
        }
    }

    /// <summary>"defaultBranch" as "Default branch".</summary>
    private static string Words(string name) => char.ToUpperInvariant(name[0]) + Humps().Replace(name[1..], m => " " + m.Value.ToLowerInvariant());

    private static string Plain(JsonNode value) => value.GetValueKind() switch
    {
        JsonValueKind.True => "yes",
        JsonValueKind.False => "no",
        JsonValueKind.Array => string.Join(", ", value.AsArray().Select(v => v?.ToString())),
        _ => value.ToString(),
    };

    internal static string? Field(string json, string name) => Parse(json)?[name]?.GetValue<string>();

    internal static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null; // Cut off, because it was too long.
        }
    }

    private static string Difference(string before, string after)
    {
        var lines = LineDiff.Compare(before, after).Where(l => l.Kind != ' ').Select(l => $"{l.Kind} {l.Text}").ToList();
        return lines.Count == 0 ? "Only name or description." : string.Join('\n', lines);
    }

    internal static string? Text(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    internal static string Say(ToolResult result) => result.Succeeded ? result.Text : "Failed: " + result.Text;

    [GeneratedRegex("[A-Z]")]
    private static partial Regex Humps();
}
