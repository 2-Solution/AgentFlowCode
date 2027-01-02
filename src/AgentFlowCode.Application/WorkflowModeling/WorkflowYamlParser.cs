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
        [YamlMember(Alias = "events")] public List<EventDto>? Events { get; set; }
    }

    /// <summary>An event that starts the workflow, with its filter (ADR 0065).</summary>
    public sealed class EventDto
    {
        [YamlMember(Alias = "on")] public string? On { get; set; }
        [YamlMember(Alias = "type")] public string? Type { get; set; }
        [YamlMember(Alias = "stage")] public string? Stage { get; set; }
        [YamlMember(Alias = "repository")] public string? Repository { get; set; }
        [YamlMember(Alias = "cron")] public string? Cron { get; set; }
        [YamlMember(Alias = "zone")] public string? Zone { get; set; }
    }

    public sealed class ActionDto
    {
        [YamlMember(Alias = "kind")] public string? Kind { get; set; }
        [YamlMember(Alias = "id")] public string? Id { get; set; }
        [YamlMember(Alias = "title")] public string? Title { get; set; }
        [YamlMember(Alias = "agent")] public AgentDto? Agent { get; set; }
        [YamlMember(Alias = "question")] public QuestionDto? Question { get; set; }

        /// <summary>Operation of a System action (ADR 0035).</summary>
        [YamlMember(Alias = "run")] public string? Run { get; set; }
        [YamlMember(Alias = "uses")] public string? Uses { get; set; }
        [YamlMember(Alias = "with")] public Dictionary<string, string?>? With { get; set; }
        [YamlMember(Alias = "harness")] public string? Harness { get; set; }
        [YamlMember(Alias = "stage")] public string? Stage { get; set; }
        [YamlMember(Alias = "state")] public string? State { get; set; }
        [YamlMember(Alias = "channel")] public string? Channel { get; set; }
        [YamlMember(Alias = "message")] public string? Message { get; set; }
        [YamlMember(Alias = "limit")] public int? Limit { get; set; }
        [YamlMember(Alias = "start")] public string? Start { get; set; }
        [YamlMember(Alias = "address")] public string? Address { get; set; }
        [YamlMember(Alias = "load")] public LoadDto? Load { get; set; }
        [YamlMember(Alias = "commands")] public List<string>? Commands { get; set; }
        [YamlMember(Alias = "onFailure")] public string? OnFailure { get; set; }
        [YamlMember(Alias = "maxLoops")] public int? MaxLoops { get; set; }
        [YamlMember(Alias = "onGiveUp")] public string? OnGiveUp { get; set; }
        [YamlMember(Alias = "timeoutMinutes")] public int? TimeoutMinutes { get; set; }

        /// <summary>Labels of the runner (ADR 0060).</summary>
        [YamlMember(Alias = "needs")] public List<string>? Needs { get; set; }

        /// <summary>The step that follows, when it is not the next one of the list (ADR 0042).</summary>
        [YamlMember(Alias = "next")] public string? Next { get; set; }

        /// <summary>Ways out of a Decision; else names the way when none fits.</summary>
        [YamlMember(Alias = "cases")] public List<CaseDto>? Cases { get; set; }
        [YamlMember(Alias = "else")] public string? Else { get; set; }

        /// <summary>Branches of a Parallel action; each branch is a list of InvokeAgent actions.</summary>
        [YamlMember(Alias = "branches")] public List<List<ActionDto>>? Branches { get; set; }
    }

    public sealed class LoadDto
    {
        [YamlMember(Alias = "path")] public string? Path { get; set; }
        [YamlMember(Alias = "users")] public int? Users { get; set; }
        [YamlMember(Alias = "seconds")] public int? Seconds { get; set; }
        [YamlMember(Alias = "p95Ms")] public int? P95Ms { get; set; }
        [YamlMember(Alias = "errorPercent")] public double? ErrorPercent { get; set; }
    }

    public sealed class CaseDto
    {
        [YamlMember(Alias = "when")] public string? When { get; set; }
        [YamlMember(Alias = "is")] public string? Is { get; set; }
        [YamlMember(Alias = "to")] public string? To { get; set; }
    }

    public sealed class AgentDto
    {
        /// <summary>Duties of the agent, instead of those of its role.</summary>
        [YamlMember(Alias = "instructions")] public string? Instructions { get; set; }

        [YamlMember(Alias = "name")] public string? Name { get; set; }
        [YamlMember(Alias = "role")] public string? Role { get; set; }
        [YamlMember(Alias = "harness")] public string? Harness { get; set; }

        /// <summary>Inference server this node binds to (overrides the default binding).</summary>
        [YamlMember(Alias = "inference")] public string? Inference { get; set; }

        /// <summary>What the agent may use: read, write, shell (ADR 0035).</summary>
        [YamlMember(Alias = "tools")] public List<string>? Tools { get; set; }
        [YamlMember(Alias = "parallel")] public int? Parallel { get; set; }
    }

    public sealed class QuestionDto
    {
        [YamlMember(Alias = "prompt")] public string? Prompt { get; set; }
        [YamlMember(Alias = "choices")] public List<string>? Choices { get; set; }
        [YamlMember(Alias = "default")] public string? Default { get; set; }
        [YamlMember(Alias = "mode")] public string? Mode { get; set; }
        [YamlMember(Alias = "loop")] public LoopDto? Loop { get; set; }

        /// <summary>Choice the agent recommends (ADR 0029); must be a declared choice.</summary>
        [YamlMember(Alias = "recommended")] public string? Recommended { get; set; }

        /// <summary>True when the choice question also accepts a typed free-text answer (ADR 0029).</summary>
        [YamlMember(Alias = "freeText")] public bool? FreeText { get; set; }

        /// <summary>True when the agent asks its own option questions, if it has any (ADR 0031).</summary>
        [YamlMember(Alias = "agentChoices")] public bool? AgentChoices { get; set; }

        /// <summary>True when the step decides by the findings of the reviews before it (ADR 0031).</summary>
        [YamlMember(Alias = "byFindings")] public bool? ByFindings { get; set; }
    }

    public sealed class LoopDto
    {
        [YamlMember(Alias = "choice")] public string? Choice { get; set; }
        [YamlMember(Alias = "target")] public string? Target { get; set; }
        [YamlMember(Alias = "maxLoops")] public int? MaxLoops { get; set; }

        /// <summary>True when the loop needs the user's typed feedback (ADR 0031).</summary>
        [YamlMember(Alias = "feedback")] public bool? Feedback { get; set; }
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
        var events = (root.Trigger?.Events ?? []).Select(e => new StartEvent { On = e.On?.Trim() ?? string.Empty, Type = e.Type, Stage = e.Stage, Repository = e.Repository, Cron = e.Cron, Zone = e.Zone }).ToList();
        errors.AddRange(events.Select(EventKinds.WhyNot).OfType<string>().Select(e => $"trigger.events: {e}"));
        if (events.Count > 0 && triggerKind == WorkflowSpec.OnBacklog)
        {
            errors.Add("trigger.events: a workflow for a whole backlog is started by a person, who chooses the tickets.");
        }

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
                var parsed = this.ParseAction(action, ids, [.. modelActions.Select(a => a.Id)], errors);
                if (parsed is not null)
                {
                    modelActions.Add(parsed);
                }
            }
        }

        CheckFlow(modelActions, errors);
        foreach (var step in modelActions.Where(s => s.System is not null))
        {
            // A plan and its waves need a backlog, every other system step a ticket with a worktree.
            var needsBacklog = step.System!.Operation is SystemOperation.ApplyPlan or SystemOperation.StartWaves;
            if (triggerKind is not null && step.System.Operation != SystemOperation.Notify && needsBacklog != (triggerKind == WorkflowSpec.OnBacklog))
            {
                errors.Add($"system step '{step.Id}': run: {step.System.Operation} belongs to a workflow that works on {(needsBacklog ? "a backlog (trigger.kind: OnBacklog)" : "a ticket")}.");
            }
        }

        var opened = false;
        foreach (var step in modelActions)
        {
            opened |= step.System?.Operation == SystemOperation.OpenPullRequest;
            if (!opened && step.System?.Operation is SystemOperation.AwaitChecks or SystemOperation.AwaitReview or SystemOperation.MergePullRequest)
            {
                errors.Add($"system step '{step.Id}' needs an earlier step with run: {SystemOperation.OpenPullRequest}.");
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
            new WorkflowTrigger(triggerKind!) { Events = events },
            inferenceDefault,
            modelActions);
    }

    /// <summary>
    /// Parses one top-level action: an <c>InvokeAgent</c> node or a
    /// <c>Parallel</c> fork block. Registers the action id (and, for a
    /// parallel block, every branch member id) in <paramref name="ids"/> so
    /// ids stay unique across the whole workflow.
    /// </summary>
    private WorkflowAction? ParseAction(
        WorkflowYaml.ActionDto action, ISet<string> ids, List<string> priorTopLevelIds, List<string> errors)
    {
        var actionId = RequireText(action.Id, "action.id", errors);

        if (actionId is not null && !ids.Add(actionId))
        {
            errors.Add($"action id '{actionId}' is duplicated; action ids must be unique.");
        }

        if (FlowLinks.IsEnd(actionId))
        {
            errors.Add("a step must not have the id 'end'; that word stands for the end of the run.");
        }

        var flow = new StepFlow
        {
            Next = OptionalText(action.Next ?? action.Else, "next", errors),
            Cases = ParseCases(action, actionId, errors),
            OnGiveUp = OptionalText(action.OnGiveUp, "onGiveUp", errors),
            TimeoutMinutes = action.TimeoutMinutes,
            Needs = action.Needs ?? [],
        };
        if (string.Equals(action.Kind, "Decision", StringComparison.OrdinalIgnoreCase))
        {
            if (flow.Cases.Count == 0)
            {
                errors.Add($"decision '{actionId}' needs at least one case.");
            }

            return actionId is null ? null : new WorkflowAction(
                "Decision", actionId, action.Title ?? actionId, new AgentSpec(WorkflowNodeSpec.DecisionRole, WorkflowNodeSpec.DecisionRole, "system"), null) { Flow = flow };
        }

        if (string.Equals(action.Kind, "Parallel", StringComparison.OrdinalIgnoreCase))
        {
            return this.ParseParallel(action, actionId, ids, errors) is { } parallel ? parallel with { Flow = flow } : null;
        }

        if (string.Equals(action.Kind, "System", StringComparison.OrdinalIgnoreCase))
        {
            return ParseSystem(action, actionId, errors) is { } system ? system with { Flow = flow } : null;
        }

        if (string.Equals(action.Kind, "Step", StringComparison.OrdinalIgnoreCase))
        {
            if (StepUse.Parse(action.Uses) is null)
            {
                errors.Add($"step '{actionId}'.uses names an own step type and its version, such as changelog@3.");
            }

            if (action.MaxLoops is < 1)
            {
                errors.Add($"step '{actionId}'.maxLoops must be at least 1.");
            }

            return actionId is null ? null : new WorkflowAction("Step", actionId, action.Title ?? actionId, action.Harness is null ? new AgentSpec(SystemOperation.Own, "system", "system") : new AgentSpec(action.Uses ?? "?", "assistant", action.Harness), null)
            {
                Flow = flow,
                System = new SystemSpec(SystemOperation.Own, [], OptionalText(action.OnFailure, "onFailure", errors), action.MaxLoops ?? 3)
                {
                    Uses = action.Uses?.Trim(), Harness = OptionalText(action.Harness, "harness", errors),
                    With = (action.With ?? []).Where(w => !string.IsNullOrWhiteSpace(w.Value)).ToDictionary(w => w.Key, w => w.Value!),
                },
            };
        }

        if (!string.Equals(action.Kind, "InvokeAgent", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"action '{actionId}' has unsupported kind '{action.Kind}'; only 'InvokeAgent', 'Parallel', 'System', 'Step' and 'Decision' are supported.");
            return null;
        }

        // Loop targets of a top-level action may reference any earlier
        // top-level action or the action itself (branch members are not
        // addressable from outside their branch, ADR 0017).
        return this.ParseInvokeAgent(action, actionId, branchPriorIds: null, priorTopLevelIds, errors) is { } agent
            ? agent with { Flow = flow with { OnFailure = OptionalText(action.OnFailure, "onFailure", errors) } }
            : null;
    }

    /// <summary>
    /// Parses a <c>Parallel</c> fork block: at least two branches, each a
    /// non-empty list of <c>InvokeAgent</c> actions. Branch-internal question
    /// loops may only target earlier actions of the same branch or the action
    /// itself; they must not cross branch boundaries (ADR 0017).
    /// </summary>
    private WorkflowAction? ParseParallel(
        WorkflowYaml.ActionDto action, string? actionId, ISet<string> ids, List<string> errors)
    {
        var label = actionId ?? "?";

        if (action.Agent is not null || action.Question is not null)
        {
            errors.Add($"parallel block '{label}' must not define an agent or a question; it only forks branches.");
        }

        if (action.Branches is null || action.Branches.Count < 2)
        {
            errors.Add($"parallel block '{label}' must define at least 2 branches under 'branches'.");
            return null;
        }

        var branches = new List<IReadOnlyList<WorkflowAction>>();
        for (var b = 0; b < action.Branches.Count; b++)
        {
            var branchDto = action.Branches[b];
            if (branchDto is null || branchDto.Count == 0)
            {
                errors.Add($"branch {b + 1} of parallel block '{label}' must define at least one action.");
                branches.Add([]);
                continue;
            }

            var branchPriorIds = new List<string>();
            var members = new List<WorkflowAction>();
            foreach (var memberDto in branchDto)
            {
                var memberId = RequireText(memberDto.Id, $"branch {b + 1} of parallel '{label}'.action.id", errors);

                if (memberId is not null && !ids.Add(memberId))
                {
                    errors.Add($"action id '{memberId}' is duplicated; action ids must be unique.");
                }

                var member = this.ParseInvokeAgent(memberDto, memberId, branchPriorIds, [], errors);
                if (member is not null)
                {
                    if (member.Agent?.Tools?.Contains(AgentTool.Write) == true)
                    {
                        errors.Add($"action '{member.Id}' must not use the tool 'write' inside a parallel block; the branches share one worktree.");
                    }

                    members.Add(member);
                    branchPriorIds.Add(member.Id);
                }
            }

            branches.Add(members);
        }

        if (actionId is null)
        {
            return null;
        }

        return new WorkflowAction("Parallel", actionId, action.Title ?? actionId, null, null, branches);
    }

    /// <summary>
    /// Parses one <c>InvokeAgent</c> action. <paramref name="priorTopLevelIds"/>
    /// carries the ids a question loop may reference: for a top-level action
    /// these are the earlier top-level actions (plus the action itself,
    /// handled in <see cref="ParseQuestion"/>); inside a parallel branch they
    /// are the earlier actions of the same branch only.
    /// </summary>
    private WorkflowAction? ParseInvokeAgent(
        WorkflowYaml.ActionDto action,
        string? actionId,
        List<string>? branchPriorIds,
        List<string> priorTopLevelIds,
        List<string> errors)
    {
        var label = actionId ?? "?";
        var agentName = RequireText(action.Agent?.Name, $"action '{label}'.agent.name", errors);
        var role = RequireText(action.Agent?.Role, $"action '{label}'.agent.role", errors);
        var harness = RequireText(action.Agent?.Harness, $"action '{label}'.agent.harness", errors);
        var inference = OptionalText(action.Agent?.Inference, $"action '{label}'.agent.inference", errors);

        QuestionSpec? question = null;
        if (action.Question is not null)
        {
            var priorIds = branchPriorIds ?? priorTopLevelIds;
            question = this.ParseQuestion(label, action.Question, priorIds, errors);
        }

        if (actionId is null)
        {
            return null;
        }

        return new WorkflowAction(
            "InvokeAgent",
            actionId,
            action.Title ?? actionId,
            new AgentSpec(agentName ?? "?", role ?? "?", harness ?? "?", inference, ParseTools(label, action.Agent?.Tools, errors), OptionalText(action.Agent?.Instructions, $"action '{label}'.agent.instructions", errors), Math.Clamp(action.Agent?.Parallel ?? 1, 1, Execution.WorkPackages.MaxParallel)),
            question);
    }

    private static List<FlowCase> ParseCases(WorkflowYaml.ActionDto action, string? actionId, List<string> errors)
    {
        var cases = new List<FlowCase>();
        foreach (var dto in action.Cases ?? [])
        {
            var when = DecisionSubject.All.FirstOrDefault(s => string.Equals(s, dto.When, StringComparison.OrdinalIgnoreCase));
            if (when is null || string.IsNullOrWhiteSpace(dto.Is) || string.IsNullOrWhiteSpace(dto.To))
            {
                errors.Add($"each case of decision '{actionId}' needs when ({string.Join(", ", DecisionSubject.All)}), is and to.");
                continue;
            }

            if ((when == DecisionSubject.Size && !(int.TryParse(dto.Is, out var lines) && lines > 0))
                || (when == DecisionSubject.Findings && dto.Is.Trim().ToLowerInvariant() is not ("blocking" or "none"))
                || (when == DecisionSubject.Result && !(dto.Is.Split('=', 2) is [var result, _] && result.Contains('.'))))
            {
                errors.Add($"decision '{actionId}': '{dto.Is}' does not fit 'when: {when}' (size takes a number of lines, findings takes blocking or none, result takes step.name=value).");
            }

            cases.Add(new FlowCase(when, dto.Is.Trim(), dto.To.Trim()));
        }

        return cases;
    }

    /// <summary>
    /// Connections lead to steps further down; only the loops, which count
    /// their rounds, lead back. So every run ends.
    /// </summary>
    private static void CheckFlow(List<WorkflowAction> actions, List<string> errors)
    {
        var steps = actions.Select(a => new FlowLinks.Step(a.Id, a.Flow, a.System?.OnFailure, a.IsDecision, a.Question?.LoopTarget)).ToList();
        for (var i = 0; i < actions.Count; i++)
        {
            var (action, flow) = (actions[i], actions[i].Flow);
            if (flow.Cases.Count > 0 && !action.IsDecision)
            {
                errors.Add($"step '{action.Id}': only a Decision has cases.");
            }

            if (flow.OnGiveUp is not null && action.System is not { OnFailure: not null })
            {
                errors.Add($"step '{action.Id}': onGiveUp belongs to a system step with onFailure.");
            }

            if ((flow.OnFailure is not null || flow.TimeoutMinutes is not null) && (action.Agent is null || action.System is not null || action.IsDecision || action.Question is not null))
            {
                errors.Add($"step '{action.Id}': onFailure and timeoutMinutes belong to an agent step without a question.");
            }

            if (flow.Needs.Count > 0 && (flow.Needs.Any(n => n is not { Length: > 0 and <= 40 } || !n.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
                || !(action.System is { } work ? SystemOperation.HasCommands(work.Operation) || work.Operation == SystemOperation.Own : action.Agent is not null && !action.IsDecision && action.Branches is null)))
            {
                errors.Add($"step '{action.Id}': 'needs' lists labels of a runner, such as windows, for an agent or a step with commands.");
            }

            if (flow.TimeoutMinutes is < 1)
            {
                errors.Add($"step '{action.Id}'.timeoutMinutes must be at least 1.");
            }

            foreach (var (name, target, mayGoBack) in new[] { ("next", flow.Next, false), ("onGiveUp", flow.OnGiveUp, false), ("onFailure", flow.OnFailure, false), ("onFailure", action.System?.OnFailure, true) }
                .Concat(flow.Cases.Select(c => ("case", (string?)c.To, false))))
            {
                var at = target is null || FlowLinks.IsEnd(target) ? int.MaxValue : FlowLinks.IndexOf(steps, target);
                if (at < 0 || at == i || (at < i && !mayGoBack))
                {
                    errors.Add($"step '{action.Id}': {name} '{target}' must name {(mayGoBack ? "another" : "a later")} step.");
                }
            }
        }

        errors.AddRange(FlowLinks.Unreached(steps).Select(id => $"step '{id}' is not reached by any connection; connect or remove it."));
    }

    private static List<string>? ParseTools(string label, List<string>? tools, List<string> errors)
    {
        if (tools is null)
        {
            return null;
        }

        var unknown = tools.Where(t => !AgentTool.IsKnown(t)).ToList();
        if (unknown.Count > 0 || !tools.Contains(AgentTool.Read))
        {
            errors.Add($"action '{label}'.agent.tools must contain 'read' and may contain 'write', 'shell', 'tickets', 'comment', and 'mcp:' or 'mcp-write:' with the name of a tool server.");
        }

        return tools;
    }

    private static WorkflowAction? ParseSystem(
        WorkflowYaml.ActionDto action, string? actionId, List<string> errors)
    {
        var label = actionId ?? "?";
        var operation = SystemOperation.All.FirstOrDefault(o => string.Equals(o, action.Run, StringComparison.OrdinalIgnoreCase));
        if (operation is null)
        {
            errors.Add($"system step '{label}'.run must be one of: {string.Join(", ", SystemOperation.All)}.");
        }

        if (action.Agent is not null || action.Question is not null || action.Branches is not null)
        {
            errors.Add($"system step '{label}' must not define an agent, a question or branches.");
        }

        var commands = action.Commands?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList() ?? [];
        if (SystemOperation.HasCommands(operation) != commands.Count > 0)
        {
            errors.Add($"system step '{label}': 'commands' belongs to run: checks and run: endToEndTests, which need at least one.");
        }

        if (operation is not (null or SystemOperation.EndToEndTests) && SystemOperation.NeedsStage(operation) == string.IsNullOrWhiteSpace(action.Stage))
        {
            errors.Add($"system step '{label}': 'stage' names the stage of a step that works on one.");
        }

        var (hasStart, hasStage) = (!string.IsNullOrWhiteSpace(action.Start), !string.IsNullOrWhiteSpace(action.Stage));
        if (operation == SystemOperation.EndToEndTests
            ? hasStart == hasStage || (hasStart && !(Uri.TryCreate(action.Address, UriKind.Absolute, out var address) && address is { Scheme: "http", IsLoopback: true }))
            : hasStart || action.Address is not null)
        {
            errors.Add($"system step '{label}': run: endToEndTests needs either 'stage', or 'start' with the local 'address' it answers at, such as http://127.0.0.1:3000.");
        }

        var standard = LoadSpec.Default;
        var load = action.Load is not { } l ? null
            : new LoadSpec(l.Path ?? standard.Path, l.Users ?? standard.Users, l.Seconds ?? standard.Seconds, l.P95Ms ?? standard.P95Ms, l.ErrorPercent ?? standard.ErrorPercent);
        if (load is not null && (operation != SystemOperation.LoadTest || !load.IsValid))
        {
            errors.Add($"system step '{label}': 'load' belongs to run: loadTest: a path, at most {LoadSpec.MaxUsers} users and {LoadSpec.MaxSeconds} seconds, and limits p95Ms and errorPercent.");
        }

        BacklogItemState? state = null;
        if (action.State is not null)
        {
            if (operation == SystemOperation.UpdateTicket && Enum.TryParse<BacklogItemState>(action.State, ignoreCase: true, out var known) && Enum.IsDefined(known))
            {
                state = known;
            }
            else
            {
                errors.Add($"system step '{label}': 'state' belongs to run: updateTicket and is one of: open, inProgress, done, closed.");
            }
        }

        if (action.Limit is not null && (operation != SystemOperation.StartWaves || action.Limit is < 1 or > SystemSpec.MaxLimit))
        {
            errors.Add($"system step '{label}': 'limit' belongs to run: startWaves and is between 1 and {SystemSpec.MaxLimit}.");
        }

        var hasMessage = !string.IsNullOrWhiteSpace(action.Message) && !string.IsNullOrWhiteSpace(action.Channel);
        if (operation == SystemOperation.Notify ? !hasMessage || action.Message!.Length > SystemSpec.MaxMessage : action.Message is not null || action.Channel is not null)
        {
            errors.Add($"system step '{label}': run: notify needs a 'channel' and a 'message' of at most {SystemSpec.MaxMessage} characters; other steps have neither.");
        }

        if (action.MaxLoops is < 1)
        {
            errors.Add($"system step '{label}'.maxLoops must be at least 1.");
        }

        return actionId is null || operation is null
            ? null
            : new WorkflowAction("System", actionId, action.Title ?? actionId, new AgentSpec(operation, "system", "system"), null)
            {
                System = new SystemSpec(operation, commands, action.OnFailure, action.MaxLoops ?? 3) 
                {
                    Stage = action.Stage?.Trim(), Start = action.Start?.Trim(), Address = action.Address?.Trim(),
                    Load = operation == SystemOperation.LoadTest ? load ?? LoadSpec.Default : null,
                    Channel = action.Channel?.Trim(), Message = action.Message?.Trim(),
                    State = state, Limit = operation == SystemOperation.StartWaves ? action.Limit ?? SystemSpec.DefaultLimit : null,
                },
            };
    }

    private QuestionSpec? ParseQuestion(
        string actionId, WorkflowYaml.QuestionDto dto, IEnumerable<string> priorIds, List<string> errors)
    {
        var prompt = RequireText(dto.Prompt, $"action '{actionId}'.question.prompt", errors);

        // A question with choices is answered by picking one; a question
        // without choices expects a typed free-text answer (ADR 0024).
        var choices = dto.Choices is { Count: > 0 }
            ? dto.Choices
            : null;

        var modeText = dto.Mode ?? nameof(QuestionMode.Ask);
        if (!KnownQuestionModes.Contains(modeText))
        {
            errors.Add($"action '{actionId}'.question.mode '{modeText}' is not one of: auto, ask, pause.");
        }

        string? defaultChoice = null;
        if (choices is not null)
        {
            defaultChoice = dto.Default ?? choices[0];
            if (!choices.Contains(defaultChoice))
            {
                errors.Add($"action '{actionId}'.question.default '{defaultChoice}' is not in choices.");
            }
        }
        else
        {
            // Free text: no default to pick, no choice to loop on, and auto
            // mode would have nothing to answer with.
            if (dto.Default is not null)
            {
                errors.Add($"action '{actionId}'.question.default is only valid for a question with choices; omit it for a free-text question.");
            }

            if (dto.Loop is not null)
            {
                errors.Add($"action '{actionId}'.question.loop is only valid for a question with choices; a free-text question has no choice to loop on.");
            }

            if (string.Equals(modeText, nameof(QuestionMode.Auto), StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"action '{actionId}'.question.mode 'auto' requires choices with a default; a free-text question must be ask or pause.");
            }
        }

        string? loopChoice = null;
        string? loopTarget = null;
        var maxLoops = dto.Loop?.MaxLoops ?? 1;

        if (dto.Loop is not null && choices is not null)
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

        if (choices is not null && defaultChoice is null)
        {
            return null;
        }

        // Recommended choice (ADR 0029): the workflow author states which
        // answer the agent recommends; it must be one of the declared
        // choices, and a free-text question has no choice to recommend.
        var recommended = OptionalText(dto.Recommended, $"action '{actionId}'.question.recommended", errors);
        if (recommended is not null)
        {
            if (choices is null)
            {
                errors.Add($"action '{actionId}'.question.recommended is only valid for a question with choices; a free-text question has no choice to recommend.");
            }
            else if (!choices.Contains(recommended, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"action '{actionId}'.question.recommended '{recommended}' is not in choices.");
            }
        }

        // Free-text fallback (ADR 0029): a choice question may still be
        // answerable as typed text; a question without choices is free text
        // already, so the flag adds nothing there.
        var allowFreeText = dto.FreeText ?? false;
        var agentChoices = dto.AgentChoices ?? false;
        if (agentChoices && dto.Loop is not null)
        {
            // The loop is bound to a declared choice, which the agent's own
            // options replace.
            errors.Add($"action '{actionId}'.question.agentChoices cannot be combined with question.loop.");
        }

        if (allowFreeText && choices is null && !agentChoices)
        {
            errors.Add($"action '{actionId}'.question.freeText is only valid for a question with choices; a free-text question accepts typed answers anyway.");
        }

        var byFindings = dto.ByFindings ?? false;
        var feedback = dto.Loop?.Feedback ?? false;
        if (byFindings && (loopChoice is null || string.Equals(loopTarget, actionId, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"action '{actionId}'.question.byFindings needs choices and a question.loop back to an earlier action.");
        }

        if (byFindings && agentChoices)
        {
            errors.Add($"action '{actionId}'.question.byFindings cannot be combined with agentChoices.");
        }

        if (byFindings && !string.Equals(modeText, nameof(QuestionMode.Ask), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(modeText, nameof(QuestionMode.Pause), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"action '{actionId}'.question.byFindings needs mode ask or pause: a person decides when the rounds are used up.");
        }

        if (feedback && allowFreeText)
        {
            errors.Add($"action '{actionId}'.question.freeText cannot be combined with question.loop.feedback; the typed text is the feedback.");
        }

        if (feedback && choices is not null && string.Equals(defaultChoice, loopChoice, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"action '{actionId}'.question.default must not be the loop choice when question.loop.feedback is set.");
        }

        return new QuestionSpec(
            prompt ?? "?",
            choices ?? [],
            defaultChoice ?? string.Empty,
            modeText,
            loopChoice,
            loopTarget,
            maxLoops,
            recommended,
            allowFreeText,
            agentChoices,
            byFindings,
            feedback);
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
