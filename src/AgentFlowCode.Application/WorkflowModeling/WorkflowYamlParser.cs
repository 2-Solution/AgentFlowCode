namespace AgentFlowCode.Application.WorkflowModeling;

using AgentFlowCode.Domain;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// Raw YAML DTOs mirroring the declarative syntax (MAF base plus AgentFlow extensions).
/// </summary>
public static class WorkflowYaml
{
    public sealed class Root
    {
        [YamlMember(Alias = "kind")] public string Kind { get; set; } = string.Empty;
        [YamlMember(Alias = "id")] public string? Id { get; set; }
        [YamlMember(Alias = "title")] public string? Title { get; set; }
        [YamlMember(Alias = "description")] public string? Description { get; set; }
        [YamlMember(Alias = "trigger")] public Trigger? Trigger { get; set; }
        [YamlMember(Alias = "inference")] public InferenceDto? Inference { get; set; }
        [YamlMember(Alias = "actions")] public List<ActionDto>? Actions { get; set; }
    }

    /// <summary>Inference-system bindings: the default system agent nodes use.</summary>
    public sealed class InferenceDto
    {
        [YamlMember(Alias = "default")] public string? Default { get; set; }
    }

    public sealed class Trigger
    {
        [YamlMember(Alias = "kind")] public string? Kind { get; set; }
    }

    public sealed class ActionDto
    {
        [YamlMember(Alias = "kind")] public string? Kind { get; set; }
        [YamlMember(Alias = "id")] public string? Id { get; set; }
        [YamlMember(Alias = "title")] public string? Title { get; set; }
        [YamlMember(Alias = "agent")] public AgentDto? Agent { get; set; }
        [YamlMember(Alias = "question")] public QuestionDto? Question { get; set; }
    }

    public sealed class AgentDto
    {
        [YamlMember(Alias = "name")] public string? Name { get; set; }
        [YamlMember(Alias = "role")] public string? Role { get; set; }
        [YamlMember(Alias = "harness")] public string? Harness { get; set; }

        /// <summary>Inference system this node binds to (overrides the default binding).</summary>
        [YamlMember(Alias = "inference")] public string? Inference { get; set; }
    }

    public sealed class QuestionDto
    {
        [YamlMember(Alias = "prompt")] public string? Prompt { get; set; }
        [YamlMember(Alias = "choices")] public List<string>? Choices { get; set; }
        [YamlMember(Alias = "default")] public string? Default { get; set; }
        [YamlMember(Alias = "mode")] public string? Mode { get; set; }
        [YamlMember(Alias = "loop")] public LoopDto? Loop { get; set; }
    }

    public sealed class LoopDto
    {
        [YamlMember(Alias = "choice")] public string? Choice { get; set; }
        [YamlMember(Alias = "target")] public string? Target { get; set; }
        [YamlMember(Alias = "maxLoops")] public int? MaxLoops { get; set; }
    }
}

/// <summary>
/// Parses and validates a declarative workflow YAML into a
/// <see cref="WorkflowDefinitionModel"/>. Validation errors are collected and
/// reported together as a single <see cref="WorkflowParseException"/>.
/// </summary>
public sealed class WorkflowYamlParser
{
    private static readonly HashSet<string> KnownQuestionModes = new(StringComparer.OrdinalIgnoreCase)
    { nameof(QuestionMode.Auto), nameof(QuestionMode.Ask), nameof(QuestionMode.Pause) };

    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>Parses and validates the YAML. Throws <see cref="WorkflowParseException"/>.</summary>
    public WorkflowDefinitionModel Parse(string yaml)
    {
        var errors = new List<string>();

        WorkflowYaml.Root? root;
        try
        {
            root = this._deserializer.Deserialize<WorkflowYaml.Root>(yaml ?? string.Empty);
        }
        catch (Exception ex)
        {
            throw new WorkflowParseException([$"YAML could not be parsed: {ex.Message}"]);
        }

        if (root is null)
        {
            throw new WorkflowParseException(["YAML document is empty."]);
        }

        // kind must be Workflow (MAF declarative base).
        if (!string.Equals(root.Kind, "Workflow", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"kind must be 'Workflow' but was '{root.Kind}'.");
        }

        var id = RequireText(root.Id, "id", errors);
        var triggerKind = RequireText(root.Trigger?.Kind, "trigger.kind", errors);
        var inferenceDefault = OptionalText(root.Inference?.Default, "inference.default", errors);
        List<WorkflowYaml.ActionDto>? actions;
        if (root.Actions is { Count: > 0 })
        {
            actions = root.Actions;
        }
        else
        {
            errors.Add("at least one action must be defined under 'actions'.");
            actions = null;
        }

        var modelActions = new List<WorkflowAction>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (actions is not null)
        {
            foreach (var action in actions)
            {
                var actionId = RequireText(action.Id, "action.id", errors);

                if (actionId is not null && !ids.Add(actionId))
                {
                    errors.Add($"action id '{actionId}' is duplicated; action ids must be unique.");
                }

                if (!string.Equals(action.Kind, "InvokeAgent", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"action '{actionId}' has unsupported kind '{action.Kind}'; only 'InvokeAgent' is supported in this slice.");
                    continue;
                }

                var agentName = RequireText(action.Agent?.Name, $"action '{actionId}'.agent.name", errors);
                var role = RequireText(action.Agent?.Role, $"action '{actionId}'.agent.role", errors);
                var harness = RequireText(action.Agent?.Harness, $"action '{actionId}'.agent.harness", errors);
                var inference = OptionalText(action.Agent?.Inference, $"action '{actionId}'.agent.inference", errors);

                QuestionSpec? question = null;
                if (action.Question is not null)
                {
                    question = this.ParseQuestion(actionId ?? "?", action.Question, modelActions.Select(a => a.Id), errors);
                }

                if (actionId is not null)
                {
                    modelActions.Add(new WorkflowAction(
                        "InvokeAgent",
                        actionId,
                        action.Title ?? actionId,
                        new AgentSpec(agentName ?? "?", role ?? "?", harness ?? "?", inference),
                        question));
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new WorkflowParseException(errors);
        }

        return new WorkflowDefinitionModel(
            "Workflow",
            id!,
            root.Title ?? id!,
            root.Description ?? string.Empty,
            new WorkflowTrigger(triggerKind!),
            inferenceDefault,
            modelActions);
    }

    private QuestionSpec? ParseQuestion(
        string actionId, WorkflowYaml.QuestionDto dto, IEnumerable<string> priorIds, List<string> errors)
    {
        var prompt = RequireText(dto.Prompt, $"action '{actionId}'.question.prompt", errors);

        var choices = dto.Choices is { Count: > 0 }
            ? dto.Choices
            : null;
        if (choices is null)
        {
            errors.Add($"action '{actionId}'.question must define at least one choice.");
        }

        var modeText = dto.Mode ?? nameof(QuestionMode.Ask);
        if (!KnownQuestionModes.Contains(modeText))
        {
            errors.Add($"action '{actionId}'.question.mode '{modeText}' is not one of: auto, ask, pause.");
        }

        string? defaultChoice = null;
        if (choices is { Count: > 0 })
        {
            defaultChoice = dto.Default ?? choices[0];
            if (!choices.Contains(defaultChoice))
            {
                errors.Add($"action '{actionId}'.question.default '{defaultChoice}' is not in choices.");
            }
        }

        string? loopChoice = null;
        string? loopTarget = null;
        var maxLoops = dto.Loop?.MaxLoops ?? 1;

        if (dto.Loop is not null)
        {
            loopChoice = RequireText(dto.Loop.Choice, $"action '{actionId}'.question.loop.choice", errors);
            loopTarget = RequireText(dto.Loop.Target, $"action '{actionId}'.question.loop.target", errors);

            if (loopTarget is not null
                && !priorIds.Contains(loopTarget, StringComparer.OrdinalIgnoreCase)
                && !string.Equals(loopTarget, actionId, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"action '{actionId}'.question.loop.target '{loopTarget}' references neither an earlier action nor the action itself.");
            }

            if (maxLoops < 1)
            {
                errors.Add($"action '{actionId}'.question.loop.maxLoops must be >= 1.");
            }
        }

        if (choices is null || defaultChoice is null)
        {
            return null;
        }

        return new QuestionSpec(
            prompt ?? "?",
            choices,
            defaultChoice,
            modeText,
            loopChoice,
            loopTarget,
            maxLoops);
    }

    private static string? RequireText(string? value, string field, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"'{field}' is required.");
            return null;
        }

        return value;
    }

    /// <summary>Returns the trimmed value when present, collects a validation error when it is blank.</summary>
    private static string? OptionalText(string? value, string field, List<string> errors)
    {
        if (value is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"'{field}' must not be empty.");
            return null;
        }

        return value.Trim();
    }
}
