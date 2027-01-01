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
    /// stub-only workflows).
    /// </summary>
    Workflow Build(WorkflowDefinitionModel model, InferenceResolution? inference);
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
/// inference system (ADR 0011) — the binding is the node's
/// <c>agent.inference</c>, the workflow's <c>inference.default</c> or the
/// registry default, in that order.
/// </summary>
public sealed class MafWorkflowFactory(IInferenceClientFactory inferenceClients, StubAgentOptions? stubAgents = null) : IMafWorkflowFactory
{
    public Workflow Build(WorkflowDefinitionModel model, InferenceResolution? inference)
    {
        var executors = new Dictionary<string, Executor>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in model.Actions.Where(a => a.IsParallel))
        {
            executors[action.Id] = new FanOutExecutor(action.Id);
        }

        foreach (var action in EnumerateActions(model))
        {
            executors[action.Id] = this.CreateExecutor(action, model, inference);
        }

        var builder = new WorkflowBuilder(executors[model.Actions[0].Id]);
        var end = new EndExecutor();
        var lastAction = model.Actions[^1];
        FanInExecutor? lastJoin = null;

        // Ids of the executors whose messages flow into the next top-level
        // element: the action itself, or — after a parallel block — its
        // aggregate join executor.
        var outgoing = new List<string>();

        for (var i = 0; i < model.Actions.Count; i++)
        {
            var action = model.Actions[i];
            var entryExecutors = outgoing.Select(id => executors[id]).ToList();

            if (action.IsParallel)
            {
                var fork = executors[action.Id];
                foreach (var entry in entryExecutors)
                {
                    builder.AddEdge(entry, fork);
                }

                var branches = action.Branches!;
                var join = new FanInExecutor(action.Id + "#join", action.Id, branches.Count);
                executors[action.Id + "#join"] = join;
                var barrierSources = new List<ExecutorBinding>();
                builder.AddFanOutEdge(fork, branches.Select(b => (ExecutorBinding)executors[b[0].Id]).ToList());

                foreach (var branch in branches)
                {
                    var scope = branch.ToDictionary(member => member.Id, member => executors[member.Id], StringComparer.OrdinalIgnoreCase);
                    this.WireChain(builder, branch, scope, join, barrierSources);
                }

                builder.AddFanInBarrierEdge(barrierSources, (ExecutorBinding)join);
                outgoing = [action.Id + "#join"];
                if (ReferenceEquals(action, lastAction))
                {
                    lastJoin = join;
                }

                continue;
            }

            var exec = executors[action.Id];
            foreach (var entry in entryExecutors)
            {
                builder.AddEdge(entry, exec);
            }

            outgoing = [action.Id];
            this.WireQuestion(builder, action, exec, executors, model.Actions, i, end, ref outgoing);
        }

        // Output: a final question flows through the end executor; otherwise
        // the last element of the flow emits the output (the last agent node
        // or, after a final parallel block, its aggregate join).
        Executor outputSource;
        if (lastAction.Question is not null)
        {
            outputSource = end;
        }
        else if (lastJoin is not null)
        {
            outputSource = lastJoin;
        }
        else
        {
            outputSource = executors[lastAction.Id];
        }

        builder.WithOutputFrom(outputSource);

        return builder.Build();
    }

    /// <summary>
    /// Wires one top-level agent action and its question, if any: the port
    /// and router route the loop choice back to its target and every other
    /// choice to the next element of the flow (the end executor only after
    /// the last action).
    /// </summary>
    private void WireQuestion(
        WorkflowBuilder builder,
        WorkflowAction action,
        Executor exec,
        Dictionary<string, Executor> executors,
        IReadOnlyList<WorkflowAction> chain,
        int index,
        EndExecutor end,
        ref List<string> outgoing)
    {
        if (action.Question is null)
        {
            return;
        }

        var port = RequestPort.Create<FlowMessage, string>(action.Id + "#q");
        var router = new RouterExecutor(action.Id + "#router");
        builder.AddEdge(exec, port);
        builder.AddEdge(port, router);

        // A question node does not hand over directly: the next element is
        // reached through the router's default (the answered choice), so the
        // flow waits for the answer.
        outgoing = [];

        Executor defaultTarget;
        if (index + 1 < chain.Count)
        {
            var next = new ContinueExecutor(action.Id + "#next", action.Id);
            builder.AddEdge(next, executors[chain[index + 1].Id]);
            defaultTarget = next;
        }
        else
        {
            defaultTarget = end;
        }

        var question = action.Question;
        if (question.LoopChoice is not null
            && question.LoopTarget is not null
            && executors.TryGetValue(question.LoopTarget, out var target))
        {
            var loopIn = new LoopInExecutor(action.Id + "#loopin", action.Id, question.LoopTarget, question.LoopChoice);
            builder.AddEdge(loopIn, target);
            builder.AddSwitch(router, sb => sb
                .AddCase((string? s) => string.Equals(s, question.LoopChoice, StringComparison.OrdinalIgnoreCase), loopIn)
                .WithDefault(defaultTarget));
        }
        else
        {
            builder.AddSwitch(router, sb => sb.WithDefault(defaultTarget));
        }
    }

    /// <summary>
    /// Wires one branch of a parallel block as a chain of agent executors
    /// ending in the branch's join report: a question-less tail reports
    /// through the fan-in barrier directly, a tail with a question reports
    /// through its continue executor after the question was answered.
    /// Branch-internal loops resolve their target inside the branch scope.
    /// </summary>
    /// <returns>True when any action of the branch declares a question.</returns>
    private bool WireChain(
        WorkflowBuilder builder,
        IReadOnlyList<WorkflowAction> chain,
        Dictionary<string, Executor> scope,
        FanInExecutor join,
        List<ExecutorBinding> barrierSources)
    {
        var hasQuestion = false;
        Executor? previous = null;

        for (var i = 0; i < chain.Count; i++)
        {
            var action = chain[i];
            var exec = scope[action.Id];
            if (previous is not null)
            {
                builder.AddEdge(previous, exec);
            }

            previous = exec;

            if (action.Question is null)
            {
                if (i == chain.Count - 1)
                {
                    barrierSources.Add(exec);
                }

                continue;
            }

            hasQuestion = true;
            var port = RequestPort.Create<FlowMessage, string>(action.Id + "#q");
            var router = new RouterExecutor(action.Id + "#router");
            builder.AddEdge(exec, port);
            builder.AddEdge(port, router);

            var next = new ContinueExecutor(action.Id + "#next", action.Id);
            Executor defaultTarget = next;
            if (i + 1 < chain.Count)
            {
                builder.AddEdge(next, scope[chain[i + 1].Id]);
            }
            else
            {
                // The answered tail reports the branch result to the join.
                barrierSources.Add(next);
            }

            var question = action.Question;
            if (question.LoopChoice is not null
                && question.LoopTarget is not null
                && scope.TryGetValue(question.LoopTarget, out var target))
            {
                var loopIn = new LoopInExecutor(action.Id + "#loopin", action.Id, question.LoopTarget, question.LoopChoice);
                builder.AddEdge(loopIn, target);
                builder.AddSwitch(router, sb => sb
                    .AddCase((string? s) => string.Equals(s, question.LoopChoice, StringComparison.OrdinalIgnoreCase), loopIn)
                    .WithDefault(defaultTarget));
            }
            else
            {
                builder.AddSwitch(router, sb => sb.WithDefault(defaultTarget));
            }
        }

        return hasQuestion;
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
        InferenceResolution? inference)
    {
        var agent = action.Agent!;
        var proposesChoices = action.Question?.AgentChoices ?? false;
        if (IsStub(agent.Harness))
        {
            return new StubAgentExecutor(action.Id, agent.Role, agent.Harness, proposesChoices, stubAgents?.Delay ?? TimeSpan.Zero);
        }

        var system = ResolveSystem(action, model, inference);
        return new InferenceAgentExecutor(
            action.Id, agent.Role, agent.Harness, system, inferenceClients.Create(system), proposesChoices);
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
                $"Node '{action.Id}' uses harness '{action.Agent.Harness}' but no inference system is bound; "
                + "declare agent.inference, inference.default or flag a registry entry as default.");
        }

        if (inference?.Systems.TryGetValue(bindingName, out var system) is not true || system is null)
        {
            throw new WorkflowInferenceException(
                $"Node '{action.Id}' binds to inference system '{bindingName}' which is not registered; "
                + "add it to the inference-system registry first.");
        }

        return system;
    }
}
