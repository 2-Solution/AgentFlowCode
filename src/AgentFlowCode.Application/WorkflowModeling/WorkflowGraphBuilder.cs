namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Builds the renderable <see cref="WorkflowGraph"/> from a validated
/// <see cref="WorkflowDefinitionModel"/>. The first slice executes actions in
/// declaration order (sequential edges); a question with a loop adds a
/// labelled loop edge back to its target node.
/// </summary>
public static class WorkflowGraphBuilder
{
    public static WorkflowGraph Build(WorkflowDefinitionModel model)
    {
        var nodes = model.Actions
            .Select(a => new WorkflowGraphNode(
                a.Id,
                a.Title,
                a.Agent.Role,
                a.Agent.Name,
                a.Agent.Harness,
                HasQuestion: a.Question is not null))
            .ToList();

        var edges = new List<WorkflowGraphEdge>();
        for (var i = 0; i < model.Actions.Count - 1; i++)
        {
            edges.Add(new WorkflowGraphEdge(model.Actions[i].Id, model.Actions[i + 1].Id, Label: null, IsLoop: false));
        }

        var questions = new List<WorkflowGraphQuestion>();
        foreach (var action in model.Actions)
        {
            if (action.Question is null)
            {
                continue;
            }

            questions.Add(new WorkflowGraphQuestion(
                action.Id,
                action.Question.Prompt,
                action.Question.Choices,
                action.Question.Default,
                Enum.Parse<Domain.QuestionMode>(action.Question.Mode, ignoreCase: true),
                action.Question.LoopChoice,
                action.Question.LoopTarget,
                action.Question.MaxLoops));

            if (action.Question.LoopChoice is not null && action.Question.LoopTarget is not null)
            {
                edges.Add(new WorkflowGraphEdge(action.Id, action.Question.LoopTarget, action.Question.LoopChoice, IsLoop: true));
            }
        }

        return new WorkflowGraph(model.Id, model.Title, model.Description, model.Trigger.Kind, nodes, edges, questions);
    }
}
