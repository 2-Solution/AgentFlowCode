namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Builds executable MAF workflows from declarative models.
/// </summary>
public interface IMafWorkflowFactory
{
    /// <summary>
    /// Builds the workflow. <paramref name="inference"/> resolves the
    /// inference-system bindings of real agent nodes (may be null for
    /// stub-only workflows). <paramref name="dossier"/> carries what every
    /// agent of the run has to know (ADR 0033).
    /// </summary>
    Workflow Build(WorkflowDefinitionModel model, InferenceResolution? inference, RunDossier? dossier = null);
}

/// <summary>
/// Builds a Microsoft Agent Framework <see cref="Workflow"/> graph from a
/// validated declarative <see cref="WorkflowDefinitionModel"/> (loader
/// decision documented in docs/adr/0002-declarative-yaml-format.md, parallel
/// mapping in docs/adr/0018-parallel-grammar.md): sequential agent
/// executors, a RequestPort plus switch for questions (human-in-the-loop)
/// and an implicit end executor that yields the output. A parallel block
/// becomes a fan-out executor feeding every branch head and a fan-in
/// barrier plus aggregate join executor that lets the successor run once
/// after all branches completed. Nodes with harness "stub" run
/// deterministic stub agents; every other harness runs on the bound
/// inference server (ADR 0011) — the binding is the node's
/// <c>agent.inference</c>, the workflow's <c>inference.default</c> or the
/// registry default, in that order.
/// </summary>
public sealed class MafWorkflowFactory(IInferenceClientFactory inferenceClients, StubAgentOptions? stubAgents = null, ICodingAgents? codingAgents = null,
    IPullRequests? pullRequests = null, SystemStepOptions? systemSteps = null, Stages.StageTools? stages = null, INotifier? notifier = null) : IMafWorkflowFactory
{
    public Workflow Build(WorkflowDefinitionModel model, InferenceResolution? inference, RunDossier? dossier = null)
    {
        if (dossier is not null)
        {
            dossier.SplitsWork = EnumerateActions(model).Any(a => a.Agent is { Parallel: > 1 });
        }

        var executors = new Dictionary<string, Executor>(StringComparer.OrdinalIgnoreCase);
        var reviewers = ReviewersOf(model);
        foreach (var action in model.Actions.Where(a => a.IsParallel))
        {
            executors[action.Id] = new FanOutExecutor(action.Id);
        }

        foreach (var action in EnumerateActions(model))
        {
            var step = this.CreateExecutor(action, model, inference, reviewers.Contains(action.Id), dossier);
            executors[action.Id] = action.Flow is { OnFailure: null, TimeoutMinutes: null } ? step : new GuardExecutor((Executor<FlowMessage, FlowMessage>)step, action.Flow, dossier?.Journal);
        }

        var builder = new WorkflowBuilder(executors[model.Actions[0].Id]);
        var end = new EndExecutor();

        // The executor a step is left by; the executor it is entered by has its id.
        var exits = new Dictionary<string, Executor>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in model.Actions)
        {
            exits[action.Id] = action.IsParallel ? WireBranches(builder, action, executors)
                : action.Question is not null ? WireQuestion(builder, action, executors[action.Id], executors)
                : executors[action.Id];
        }

        var links = FlowLinks.Of(FlowLinks.StepsOf(model));
        var endings = links.Where(l => l.To is null).Select(l => l.From).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // With one ending its own step gives the output; a question or
        // several endings meet in the end executor.
        var usesEnd = endings.Count != 1 || links.Any(l => l is { To: null, Kind: not FlowLinkKind.Next })
            || model.FindAction(endings[0]) is { IsDecision: true } or { Question: not null };
        foreach (var action in model.Actions)
        {
            var exit = exits[action.Id];
            Executor? TargetOf(FlowLink link) => link.To is null ? usesEnd ? end : null : executors[link.To];
            var own = links.Where(l => string.Equals(l.From, action.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            var next = TargetOf(own.Single(l => l.Kind == FlowLinkKind.Next));
            var others = own.Where(l => l.Kind != FlowLinkKind.Next).ToList();
            if (others.Count > 0)
            {
                // The output of the only ending comes from a pass behind the switch.
                var otherwise = next ?? (exits[action.Id] = new PassExecutor(action.Id + "#done"));
                builder.AddSwitch(exit, sb =>
                {
                    foreach (var link in others)
                    {
                        sb = sb.AddCase((FlowMessage? m) => Takes(link, m), TargetOf(link)!);
                    }

                    sb.WithDefault(otherwise);
                });
            }
            else if (next is not null)
            {
                builder.AddEdge(exit, next);
            }
        }

        builder.WithOutputFrom(usesEnd ? end : exits[endings[0]]);
        return builder.Build();
    }

    private static bool Takes(FlowLink link, FlowMessage? message) => link.Kind switch
    {
        FlowLinkKind.Case => message?.Route == link.CaseIndex,
        // A system step asks for another round; a failed agent step has none.
        FlowLinkKind.Failure => message?.Decision is FindingsDecision.Loop || (message?.Decision is FindingsDecision.GiveUp && !link.IsLoop),
        _ => message?.Decision is FindingsDecision.GiveUp,
    };

    /// <summary>Wires the branches of a parallel block and returns the join behind them.</summary>
    private static FanInExecutor WireBranches(WorkflowBuilder builder, WorkflowAction action, IReadOnlyDictionary<string, Executor> executors)
    {
        var branches = action.Branches!;
        var join = new FanInExecutor(action.Id + "#join", action.Id, branches.Count);
        var barrierSources = new List<ExecutorBinding>();
        builder.AddFanOutEdge(executors[action.Id], branches.Select(b => (ExecutorBinding)executors[b[0].Id]).ToList());
        foreach (var branch in branches)
        {
            var scope = branch.ToDictionary(member => member.Id, member => executors[member.Id], StringComparer.OrdinalIgnoreCase);
            WireChain(builder, branch, scope, barrierSources);
        }

        builder.AddFanInBarrierEdge(barrierSources, (ExecutorBinding)join);
        return join;
    }

    /// <summary>
    /// Wires the question of an action and returns the executor behind which
    /// the flow goes on. Three shapes (ADR 0031): a declared question always
    /// asks; the agent's own questions are asked when there are any and the
    /// answers go back to the same agent; a decision by findings loops or
    /// goes on by itself and asks only when a person has to decide.
    /// </summary>
    private static PassExecutor WireQuestion(
        WorkflowBuilder builder, WorkflowAction action, Executor exec, IReadOnlyDictionary<string, Executor> scope)
    {
        var question = action.Question!;
        var port = RequestPort.Create<FlowMessage, QuestionReply>(action.Id + "#q");
        var router = new RouterExecutor(action.Id + "#router");
        var done = new PassExecutor(action.Id + "#done");
        builder.AddEdge(port, router);

        if (question.AgentChoices)
        {
            var resume = new ResumeExecutor(action.Id + "#resume", action.Id);
            builder.AddSwitch(exec, sb => sb
                .AddCase((FlowMessage? m) => m is { AsksUser: true }, port)
                .WithDefault(done));
            builder.AddEdge(router, resume);
            builder.AddEdge(resume, exec);
            return done;
        }

        var next = new ContinueExecutor(action.Id + "#next", action.Id);
        builder.AddEdge(next, done);

        Executor? target = null;
        if (question is { LoopChoice: not null, LoopTarget: not null })
        {
            scope.TryGetValue(question.LoopTarget, out target);
        }

        if (question.ByFindings && target is not null)
        {
            builder.AddSwitch(exec, sb => sb
                .AddCase((FlowMessage? m) => m is { Decision: FindingsDecision.Loop }, target)
                .AddCase((FlowMessage? m) => m is { Decision: FindingsDecision.Ask }, port)
                .WithDefault(done));
        }
        else
        {
            builder.AddEdge(exec, port);
        }

        if (target is null)
        {
            builder.AddEdge(router, next);
            return done;
        }

        var loopIn = new LoopInExecutor(action.Id + "#loopin", action.Id, question.LoopTarget!, question.LoopChoice!, (exec as PassExecutor) is { } approval ? approval.Withdraw : null);
        builder.AddEdge(loopIn, target);
        builder.AddSwitch(router, sb => sb
            .AddCase((QuestionReply? r) => r is { Loops: true }, loopIn)
            .WithDefault(next));
        return done;
    }

    /// <summary>The steps whose findings the next step decides by: the one before it, or every branch end.</summary>
    private static HashSet<string> ReviewersOf(WorkflowDefinitionModel model)
    {
        var reviewers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chains = model.Actions.Where(a => a.IsParallel).SelectMany(a => a.Branches!).Append(model.Actions);
        foreach (var chain in chains)
        {
            for (var i = 1; i < chain.Count; i++)
            {
                if (chain[i].Question is { ByFindings: true } || chain[i].Flow.Cases.Any(c => c.When == DecisionSubject.Findings))
                {
                    reviewers.UnionWith(chain[i - 1].IsParallel
                        ? chain[i - 1].Branches!.Select(branch => branch[^1].Id)
                        : [chain[i - 1].Id]);
                }
            }
        }

        return reviewers;
    }

    /// <summary>
    /// Wires one branch of a parallel block as a chain of agent executors
    /// ending in the branch's join report. Branch-internal loops resolve
    /// their target inside the branch scope.
    /// </summary>
    private static void WireChain(
        WorkflowBuilder builder,
        IReadOnlyList<WorkflowAction> chain,
        IReadOnlyDictionary<string, Executor> scope,
        List<ExecutorBinding> barrierSources)
    {
        Executor? previous = null;
        foreach (var action in chain)
        {
            var exec = scope[action.Id];
            if (previous is not null)
            {
                builder.AddEdge(previous, exec);
            }

            previous = action.Question is null ? exec : WireQuestion(builder, action, exec, scope);
        }

        barrierSources.Add(previous!);
    }

    /// <summary>All actions of the model: the top-level ones plus every parallel branch member.</summary>
    private static IEnumerable<WorkflowAction> EnumerateActions(WorkflowDefinitionModel model)
    {
        foreach (var action in model.Actions)
        {
            if (action.IsParallel)
            {
                foreach (var branch in action.Branches!)
                {
                    foreach (var member in branch)
                    {
                        yield return member;
                    }
                }
            }
            else
            {
                yield return action;
            }
        }
    }

    private Executor CreateExecutor(
        WorkflowAction action,
        WorkflowDefinitionModel model,
        InferenceResolution? inference,
        bool reviews,
        RunDossier? dossier)
    {
        var agent = action.Agent!;
        if (action.IsDecision)
        {
            return new DecisionExecutor(action.Id, action.Flow, dossier ?? new RunDossier(model.Title, string.Empty), codingAgents);
        }

        if (action.System is { Uses: { } uses } own)
        {
            if (dossier?.StepTypes.GetValueOrDefault(uses) is not { } type)
            {
                throw new WorkflowInferenceException($"Step '{action.Id}' uses '{uses}', which does not exist here.");
            }

            if (type.ProblemsOf(own.With ?? new Dictionary<string, string>()).ToList() is { Count: > 0 } problems)
            {
                throw new WorkflowInferenceException($"Step '{action.Id}' ({type.Title}): {string.Join(" ", problems)}");
            }

            if (type.IsAgent)
            {
                return new OwnAgentExecutor(action.Id, own, action.Flow, type, dossier, duties => this.CreateExecutor(
                    action with { System = null, Agent = new AgentSpec(type.Id, "assistant", own.Harness ?? "claude", null, type.ChangesFiles ? AgentTool.All : [AgentTool.Read, AgentTool.Shell], duties) },
                    model, inference, reviews, dossier));
            }

            if (codingAgents is null || codingAgents.WhyUnavailable(null) is { })
            {
                throw new WorkflowInferenceException($"Step '{action.Id}' cannot run: {codingAgents?.WhyUnavailable(null) ?? "no runner is set up here."}");
            }

            AskModel? ask = null;
            if (type.AsksModel)
            {
                var server = ResolveSystem(action, model, inference);
                var client = inferenceClients.Create(server);
                ask = (instruction, text, token) => InferenceAgentExecutor.AskAsync(server, client, action.Id, instruction, text, token);
            }

            return new OwnStepExecutor(action.Id, own, action.Flow, type, dossier, codingAgents, ask);
        }

        if (action.System is { } system)
        {
            if (!SystemOperation.NeedsRepository(system.Operation))
            {
                return new SystemStepExecutor(
                    action.Id, system, action.Flow, dossier ?? new RunDossier(model.Title, string.Empty), codingAgents!, pullRequests!, stages, systemSteps ?? SystemStepOptions.Default, notifier);
            }

            return codingAgents is null || pullRequests is null || dossier is null
                ? throw new WorkflowInferenceException($"Step '{action.Id}' needs a repository and git, which are not set up here.")
                : codingAgents.WhyUnavailable(null) is { } missing
                ? throw new WorkflowInferenceException($"Step '{action.Id}' cannot run: {missing}")
                : new SystemStepExecutor(action.Id, system, action.Flow, dossier, codingAgents, pullRequests, stages, systemSteps ?? SystemStepOptions.Default);
        }

        if (action.Question is { ByFindings: true } question)
        {
            return new ConsolidateExecutor(action.Id, question.MaxLoops);
        }

        // Steps of a person or of the workflow itself; no agent works on them.
        if (agent.Role.ToLowerInvariant() is "approval" or "terminal")
        {
            return new PassExecutor(action.Id, string.Equals(agent.Role, "approval", StringComparison.OrdinalIgnoreCase) ? dossier : null);
        }

        var proposesChoices = action.Question?.AgentChoices ?? false;
        if (IsStub(agent.Harness))
        {
            return new StubAgentExecutor(action.Id, agent.Role, agent.Harness, proposesChoices, reviews, stubAgents, dossier);
        }

        if (CodingHarness.IsKnown(agent.Harness))
        {
            if (codingAgents is null || codingAgents.WhyUnavailable(agent.Harness) is { } reason && reason.Length > 0)
            {
                throw new WorkflowInferenceException(
                    $"Node '{action.Id}' uses the coding agent '{agent.Harness}': {codingAgents?.WhyUnavailable(agent.Harness) ?? "coding agents are not set up here."}");
            }

            var tools = agent.Tools ?? AgentTool.DefaultFor(agent.Role);
            if (!tools.Contains(AgentTool.Shell) && string.Equals(agent.Harness, CodingHarness.Codex, StringComparison.OrdinalIgnoreCase))
            {
                throw new WorkflowInferenceException($"Node '{action.Id}': Codex reads files with its shell and cannot work without the tool 'shell'.");
            }

            return new CodingAgentExecutor(
                action.Id, agent.Role, agent.Harness, tools, proposesChoices, reviews, dossier ?? new RunDossier(model.Title ?? model.Id, string.Empty), codingAgents, agent.Instructions, agent.Parallel, action.Flow.Needs);
        }

        var inferenceSystem = ResolveSystem(action, model, inference);
        return new InferenceAgentExecutor(
            action.Id, agent.Role, agent.Harness, inferenceSystem, inferenceClients.Create(inferenceSystem), proposesChoices, reviews, dossier, agent.Instructions);
    }

    private static bool IsStub(string harness) =>
        string.Equals(harness, "stub", StringComparison.OrdinalIgnoreCase);

    private static InferenceSystem ResolveSystem(
        WorkflowAction action,
        WorkflowDefinitionModel model,
        InferenceResolution? inference)
    {
        var bindingName = action.Agent!.InferenceSystem
            ?? model.InferenceDefault
            ?? inference?.Default?.Name;

        if (bindingName is null)
        {
            throw new WorkflowInferenceException(
                $"Node '{action.Id}' uses harness '{action.Agent.Harness}' but no inference server is bound; "
                + "declare agent.inference, inference.default or flag a registry entry as default.");
        }

        if (inference?.Systems.TryGetValue(bindingName, out var system) is not true || system is null)
        {
            throw new WorkflowInferenceException(
                $"Node '{action.Id}' binds to inference server '{bindingName}' which is not registered; "
                + "add it to the inference-system registry first.");
        }

        return system;
    }
}
