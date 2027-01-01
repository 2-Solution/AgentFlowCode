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
/// decision documented in docs/adr/0002-declarative-yaml-format.md):
/// sequential agent executors, a RequestPort plus switch for questions
/// (human-in-the-loop) and an implicit end executor that yields the output.
/// Nodes with harness "stub" run deterministic stub agents; every other
/// harness runs on the bound inference system (ADR 0011) — the binding is
/// the node's <c>agent.inference</c>, the workflow's <c>inference.default</c>
/// or the registry default, in that order.
/// </summary>
public sealed class MafWorkflowFactory(IInferenceClientFactory inferenceClients) : IMafWorkflowFactory
{
    public Workflow Build(WorkflowDefinitionModel model, InferenceResolution? inference)
    {
        var executors = new Dictionary<string, Executor>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in model.Actions)
        {
            executors[action.Id] = this.CreateExecutor(action, model, inference);
        }

        var root = executors[model.Actions[0].Id];
        var builder = new WorkflowBuilder(root);
        var end = new EndExecutor();
        var hasQuestion = false;

        for (var i = 0; i < model.Actions.Count; i++)
        {
            var action = model.Actions[i];
            var exec = executors[action.Id];

            if (i + 1 < model.Actions.Count)
            {
                builder.AddEdge(exec, executors[model.Actions[i + 1].Id]);
            }

            if (action.Question is null)
            {
                continue;
            }

            hasQuestion = true;
            var port = RequestPort.Create<FlowMessage, string>(action.Id + "#q");
            var router = new RouterExecutor(action.Id + "#router");
            builder.AddEdge(exec, port);
            builder.AddEdge(port, router);

            var question = action.Question;
            if (question.LoopChoice is not null
                && question.LoopTarget is not null
                && executors.TryGetValue(question.LoopTarget, out var target))
            {
                var loopIn = new LoopInExecutor(action.Id + "#loopin", action.Id, question.LoopTarget, question.LoopChoice);
                builder.AddEdge(loopIn, target);
                builder.AddSwitch(router, sb => sb
                    .AddCase((string? s) => string.Equals(s, question.LoopChoice, StringComparison.OrdinalIgnoreCase), loopIn)
                    .WithDefault(end));
            }
            else
            {
                builder.AddSwitch(router, sb => sb.WithDefault(end));
            }
        }

        builder.WithOutputFrom(hasQuestion ? end : executors[model.Actions[^1].Id]);

        return builder.Build();
    }

    private Executor CreateExecutor(
        WorkflowAction action,
        WorkflowDefinitionModel model,
        InferenceResolution? inference)
    {
        if (IsStub(action.Agent.Harness))
        {
            return new StubAgentExecutor(action.Id, action.Agent.Role, action.Agent.Harness);
        }

        var system = ResolveSystem(action, model, inference);
        return new InferenceAgentExecutor(
            action.Id, action.Agent.Role, action.Agent.Harness, system, inferenceClients.Create(system));
    }

    private static bool IsStub(string harness) =>
        string.Equals(harness, "stub", StringComparison.OrdinalIgnoreCase);

    private static InferenceSystem ResolveSystem(
        WorkflowAction action,
        WorkflowDefinitionModel model,
        InferenceResolution? inference)
    {
        var bindingName = action.Agent.InferenceSystem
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
