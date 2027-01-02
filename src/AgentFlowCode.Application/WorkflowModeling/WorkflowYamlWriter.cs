namespace AgentFlowCode.Application.WorkflowModeling;

using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// Writes a structured <see cref="WorkflowSpec"/> back to declarative YAML
/// (inverse of <see cref="WorkflowYamlParser"/>). The output is canonical
/// (regenerated from the spec), so it is parseable without warnings but does
/// not preserve comments or formatting of hand-written YAML.
/// </summary>
public static class WorkflowYamlWriter
{
    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .Build();

    public static string Write(WorkflowSpec spec)
    {
        var root = new Root
        {
            Kind = "Workflow",
            Id = spec.Id,
            Title = spec.Title,
            Description = spec.Description,
            Trigger = new Trigger
            {
                Kind = spec.TriggerKind,
                Events = [.. spec.Events.Select(e => new EventDto { On = e.On, Type = Text(e.Type), Stage = Text(e.Stage), Repository = Text(e.Repository), Cron = Text(e.Cron), Zone = Text(e.Zone) })],
            },
            Inference = spec.InferenceDefault is null ? null : new Inference { Default = spec.InferenceDefault },
            Actions = [.. spec.Nodes.Select(ToAction)],
        };

        return Serializer.Serialize(root);
    }

    /// <summary>Maps a parsed model to its structured spec (nodes in declaration order).</summary>
    public static WorkflowSpec ToSpec(WorkflowDefinitionModel model) => new(
        model.Id,
        model.Title,
        model.Description,
        model.Trigger.Kind,
        model.InferenceDefault,
        [.. model.Actions.Select(ToNode)])
    {
        Events = model.Trigger.Events,
    };

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static WorkflowNodeSpec ToNode(WorkflowAction action)
    {
        if (action.IsParallel)
        {
            return new WorkflowNodeSpec(action.Id, action.Title, string.Empty, "parallel", "parallel", null, null)
            {
                Flow = action.Flow,
                Branches = [.. action.Branches!.Select(branch => (IReadOnlyList<WorkflowNodeSpec>)[.. branch.Select(ToNode)])],
            };
        }

        return new WorkflowNodeSpec(
            action.Id,
            action.Title,
            action.Agent!.Name,
            action.Agent.Role,
            action.Agent.Harness,
            action.Agent.InferenceSystem,
            action.Question is null
                ? null
                : new QuestionNodeSpec(
                    action.Question.Prompt,
                    action.Question.Choices,
                    action.Question.Default,
                    action.Question.Mode,
                    action.Question.LoopChoice,
                    action.Question.LoopTarget,
                    action.Question.MaxLoops)
                {
                    Recommended = action.Question.Recommended,
                    AllowFreeText = action.Question.AllowFreeText,
                    AgentChoices = action.Question.AgentChoices,
                    ByFindings = action.Question.ByFindings,
                    LoopFeedback = action.Question.LoopFeedback,
                })
        {
            Tools = action.Agent.Tools,
            Parallel = action.Agent.Parallel,
            System = action.System,
            Flow = action.Flow,
            Instructions = action.Agent.Instructions,
        };
    }

    // YAML DTOs for the writer (serializer side only; the parser has its own).
    public sealed class Root
    {
        public string Kind { get; set; } = "Workflow";
        public string? Id { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public Trigger? Trigger { get; set; }
        public Inference? Inference { get; set; }
        public List<ActionDto> Actions { get; set; } = [];
    }

    public sealed class Trigger
    {
        public string? Kind { get; set; }
        public List<EventDto>? Events { get; set; }
    }

    public sealed class EventDto
    {
        public string? On { get; set; }
        public string? Type { get; set; }
        public string? Stage { get; set; }
        public string? Repository { get; set; }
        public string? Cron { get; set; }
        public string? Zone { get; set; }
    }

    public sealed class Inference
    {
        public string? Default { get; set; }
    }

    public sealed class ActionDto
    {
        public string Kind { get; set; } = "InvokeAgent";
        public string? Id { get; set; }
        public string? Title { get; set; }
        public AgentDto? Agent { get; set; }
        public QuestionDto? Question { get; set; }
        public string? Run { get; set; }
        public string? Uses { get; set; }
        public Dictionary<string, string>? With { get; set; }
        public string? Harness { get; set; }
        public string? Stage { get; set; }
        public string? State { get; set; }
        public int? Limit { get; set; }
        public string? Channel { get; set; }
        public string? Message { get; set; }
        public string? Start { get; set; }
        public string? Address { get; set; }
        public LoadDto? Load { get; set; }
        public List<string>? Commands { get; set; }
        public string? OnFailure { get; set; }
        public int? MaxLoops { get; set; }
        public string? OnGiveUp { get; set; }
        public int? TimeoutMinutes { get; set; }
        public List<string>? Needs { get; set; }
        public string? Next { get; set; }
        public List<CaseDto>? Cases { get; set; }
        public string? Else { get; set; }
        public List<List<ActionDto>>? Branches { get; set; }
    }

    public sealed class LoadDto
    {
        public string? Path { get; set; }
        public int Users { get; set; }
        public int Seconds { get; set; }
        [YamlMember(Alias = "p95Ms")] public int P95Ms { get; set; }
        [YamlMember(DefaultValuesHandling = DefaultValuesHandling.Preserve)] public double ErrorPercent { get; set; }
    }

    public sealed class CaseDto
    {
        public string? When { get; set; }
        public string? Is { get; set; }
        public string? To { get; set; }
    }

    public sealed class AgentDto
    {
        public string? Name { get; set; }
        public string? Role { get; set; }
        public string? Harness { get; set; }
        public string? Inference { get; set; }
        public List<string>? Tools { get; set; }
        public int? Parallel { get; set; }
        public string? Instructions { get; set; }
    }

    public sealed class QuestionDto
    {
        public string? Prompt { get; set; }
        public List<string> Choices { get; set; } = [];
        public string? Default { get; set; }
        public string? Mode { get; set; }
        public LoopDto? Loop { get; set; }

        /// <summary>Recommended choice (ADR 0029); omitted when none.</summary>
        public string? Recommended { get; set; }

        /// <summary>Typed free-text fallback of a choice question (ADR 0029).</summary>
        public bool? FreeText { get; set; }

        public bool? AgentChoices { get; set; }

        public bool? ByFindings { get; set; }
    }

    public sealed class LoopDto
    {
        public string? Choice { get; set; }
        public string? Target { get; set; }
        public int MaxLoops { get; set; } = 1;
        public bool? Feedback { get; set; }
    }

    private static ActionDto ToAction(WorkflowNodeSpec node)
    {
        if (node.Branches is { Count: >= 2 } branches)
        {
            return new ActionDto
            {
                Kind = "Parallel",
                Id = node.Id,
                Title = node.Title,
                Next = node.Flow.Next,
                Branches = branches
                    .Select(branch => branch.Select(member => ToAction(member)).ToList())
                    .ToList(),
            };
        }

        if (node.IsDecision)
        {
            return new ActionDto
            {
                Kind = "Decision",
                Id = node.Id,
                Title = node.Title,
                Cases = [.. node.Flow.Cases.Select(c => new CaseDto { When = c.When, Is = c.Is, To = c.To })],
                Else = node.Flow.Next,
            };
        }

        if (node.System is { } system)
        {
            return new ActionDto
            {
                Kind = system.Uses is null ? "System" : "Step",
                Id = node.Id,
                Title = node.Title,
                Run = system.Uses is null ? system.Operation : null,
                Uses = system.Uses,
                With = system.With is { Count: > 0 } with ? new(with.Where(w => !string.IsNullOrWhiteSpace(w.Value))) : null,
                Harness = system.Harness,
                Stage = system.Stage,
                State = system.State is { } state ? System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(state.ToString()) : null,
                Limit = system.Limit,
                Channel = system.Channel,
                Message = system.Message,
                Start = system.Start,
                Address = system.Address,
                Load = system.Load is not { } load ? null
                    : new LoadDto { Path = load.Path, Users = load.Users, Seconds = load.Seconds, P95Ms = load.P95Ms, ErrorPercent = load.ErrorPercent },
                Commands = [.. system.Commands],
                OnFailure = system.OnFailure,
                MaxLoops = system.OnFailure is null ? null : system.MaxLoops,
                OnGiveUp = node.Flow.OnGiveUp,
                TimeoutMinutes = system.Uses is null ? null : node.Flow.TimeoutMinutes,
                Needs = node.Flow.Needs.Count == 0 ? null : [.. node.Flow.Needs],
                Next = node.Flow.Next,
            };
        }

        return new ActionDto()
        {
            Id = node.Id,
            Title = node.Title,
            Next = node.Flow.Next,
            OnFailure = node.Flow.OnFailure,
            TimeoutMinutes = node.Flow.TimeoutMinutes,
            Needs = node.Flow.Needs.Count == 0 ? null : [.. node.Flow.Needs],
            Agent = new AgentDto
            {
                Name = node.AgentName,
                Role = node.Role,
                Harness = node.Harness,
                Inference = node.Inference,
                Tools = node.Tools is null ? null : [.. node.Tools],
                Parallel = node.Parallel > 1 ? node.Parallel : null,
                Instructions = string.IsNullOrWhiteSpace(node.Instructions) ? null : node.Instructions,
            },
            Question = node.Question is null
                ? null
                : new QuestionDto
                {
                    Prompt = node.Question.Prompt,
                    Choices = [.. node.Question.Choices],
                    // Free-text questions (no choices, ADR 0024) carry no
                    // default; the writer omits it so the YAML stays canonical.
                    // Same for recommended (ADR 0029) and the free-text flag:
                    // a question without choices has no choice to recommend
                    // and accepts typed answers anyway.
                    Default = node.Question.Choices.Count == 0 ? null : node.Question.Default,
                    Recommended = node.Question.Choices.Count == 0 || string.IsNullOrWhiteSpace(node.Question.Recommended) ? null : node.Question.Recommended,
                    FreeText = node.Question.AllowFreeText && (node.Question.Choices.Count > 0 || node.Question.AgentChoices) ? true : null,
                    AgentChoices = node.Question.AgentChoices ? true : null,
                    ByFindings = node.Question.ByFindings ? true : null,
                    Mode = node.Question.Mode,
                    Loop = string.IsNullOrWhiteSpace(node.Question.LoopChoice) || string.IsNullOrWhiteSpace(node.Question.LoopTarget)
                        ? null
                        : new LoopDto
                        {
                            Choice = node.Question.LoopChoice,
                            Target = node.Question.LoopTarget,
                            MaxLoops = node.Question.MaxLoops,
                            Feedback = node.Question.LoopFeedback ? true : null,
                        },
                },
        };
    }
}
