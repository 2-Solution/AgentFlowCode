namespace AgentFlowCode.Application.Execution;

using Microsoft.Agents.AI.Workflows;
using AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Builds executable MAF workflows from declarative models.
/// </summary>
public interface IMafWorkflowFactory
{
    Workflow Build(WorkflowDefinitionModel model);
}

/// <summary>
/// Builds a Microsoft Agent Framework <see cref="Workflow"/> graph from a
/// validated declarative <see cref="WorkflowDefinitionModel"/> (loader
/// decision documented in docs/adr/0002-declarative-yaml-format.md):
/// sequential agent executors, a RequestPort plus switch for questions
/// (human-in-the-loop) and an implicit end executor that yields the output.
/// </summary>
public sealed class MafWorkflowFactory : IMafWorkflowFactory
{
    public Workflow Build(WorkflowDefinitionModel model)
    {
        var executors = new Dictionary<string, Executor>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in model.Actions)
        {
            executors[action.Id] = new StubAgentExecutor(action.Id, action.Agent.Role, action.Agent.Harness);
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
}
