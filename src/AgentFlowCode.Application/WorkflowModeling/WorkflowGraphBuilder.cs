namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Builds the renderable <see cref="WorkflowGraph"/> from a validated
/// <see cref="WorkflowDefinitionModel"/>. Without a parallel block the
/// actions execute in declaration order (sequential edges); a question with
/// a loop adds a labelled loop edge back to its target node. A parallel
/// block (ADR 0017) becomes a fork node whose fan-out edges reach every
/// branch head and whose branch tails fan in to the next action — the join.
/// </summary>
public static class WorkflowGraphBuilder
{
    public static WorkflowGraph Build(WorkflowDefinitionModel model)
    {
        var nodes = new List<WorkflowGraphNode>();
        var edges = new List<WorkflowGraphEdge>();

        var links = FlowLinks.Of(FlowLinks.StepsOf(model));
        foreach (var action in model.Actions)
        {
            var ends = new List<string> { action.Id };
            if (action.IsParallel)
            {
                nodes.Add(new WorkflowGraphNode(
                    action.Id, action.Title, Role: "parallel", AgentName: "fork", Harness: "parallel",
                    HasQuestion: false, IsParallel: true));
                foreach (var branch in action.Branches!)
                {
                    nodes.AddRange(branch.Select(NodeOf));
                    edges.Add(new WorkflowGraphEdge(action.Id, branch[0].Id, Label: null, IsLoop: false));
                    edges.AddRange(branch.Zip(branch.Skip(1), (a, b) => new WorkflowGraphEdge(a.Id, b.Id, Label: null, IsLoop: false)));
                }

                ends = [.. action.Branches.Select(b => b[^1].Id)];
            }
            else
            {
                nodes.Add(NodeOf(action));
            }

            edges.AddRange(links.Where(l => l.From == action.Id && l.To is not null)
                .SelectMany(l => ends.Select(end => new WorkflowGraphEdge(end, l.To!, l.Label, l.IsLoop))));
        }

        var questions = new List<WorkflowGraphQuestion>();
        foreach (var action in EnumerateActions(model))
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
                action.Question.MaxLoops,
                action.Question.Recommended,
                action.Question.AllowFreeText,
                action.Question.AgentChoices,
                action.Question.ByFindings,
                action.Question.LoopFeedback));

            if (action.Question.LoopChoice is not null && action.Question.LoopTarget is not null)
            {
                edges.Add(new WorkflowGraphEdge(action.Id, action.Question.LoopTarget, action.Question.LoopChoice, IsLoop: true));
            }
        }

        return new WorkflowGraph(model.Id, model.Title, model.Description, model.Trigger.Kind, nodes, edges, questions);
    }

    private static WorkflowGraphNode NodeOf(WorkflowAction action) => new(
        action.Id,
        action.Title,
        action.Agent!.Role,
        action.Agent.Name,
        action.Agent.Harness,
        HasQuestion: action.Question is not null,
        IsParallel: false,
        IsFreeTextQuestion: action.Question is { IsFreeText: true, AgentChoices: false },
        AllowsFreeText: action.Question is { AllowFreeText: true },
        AsksOnlyIfNeeded: action.Question is { AgentChoices: true } or { ByFindings: true });

    /// <summary>All agent actions of the model: the top-level ones plus every parallel branch member.</summary>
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
}
