namespace AgentFlowCode.Web.Services.RunView;

using AgentFlowCode.Application.WorkflowModeling;

/// <summary>Who does a step: an agent, the system or a person (issue #89). One rule for the editor, the list of steps and the run.</summary>
public static class StepActors
{
    public static readonly IReadOnlyList<RunCardKind> All = [RunCardKind.Agent, RunCardKind.System, RunCardKind.Approval];

    public static string Word(RunCardKind kind) => kind switch { RunCardKind.System => L.T("System"), RunCardKind.Approval => L.T("Person"), _ => L.T("Agent") };

    public static string Meaning(RunCardKind kind) => kind switch
    {
        RunCardKind.System => L.T("Fixed rules, no model: the same input gives the same result."),
        RunCardKind.Approval => L.T("A person decides; the run waits."),
        _ => L.T("A model works on it; the result can differ from run to run."),
    };

    /// <summary>The CSS class that gives a card its form.</summary>
    public static string Css(RunCardKind kind) => "by-" + Key(kind);

    /// <summary>The same in every language, for class names.</summary>
    public static string Key(RunCardKind kind) => kind switch { RunCardKind.System => "system", RunCardKind.Approval => "person", _ => "agent" };

    public static RunCardKind Of(string role, string agentName, bool asks)
    {
        bool Is(params string[] roles) => roles.Contains(role, StringComparer.OrdinalIgnoreCase);

        // The last step is a person's once it asks for a confirmation (ADR 0031).
        if (Is("approval") || string.Equals(agentName, "approval", StringComparison.OrdinalIgnoreCase) || (Is("terminal") && asks))
        {
            return RunCardKind.Approval;
        }

        return Is("system", "consolidate", "consolidator", "terminal", WorkflowNodeSpec.DecisionRole) ? RunCardKind.System : RunCardKind.Agent;
    }

    public static RunCardKind Of(WorkflowNodeSpec node) =>
        node.System is not null ? node.System.Harness is null ? RunCardKind.System : RunCardKind.Agent : Of(node.Role, node.AgentName, node.Question is not null);

    /// <summary>A step of the list of steps to add, before it is in a workflow.</summary>
    public static RunCardKind Of(StepType type) => type.Key switch
    {
        StepCatalog.Approval or StepCatalog.Done => RunCardKind.Approval,
        StepCatalog.Architect or StepCatalog.Designer or StepCatalog.Orchestrator or StepCatalog.Implementer or StepCatalog.Reviews
            or StepCatalog.CodeReview or StepCatalog.SecurityReview or StepCatalog.Verification or StepCatalog.OwnAgent or StepCatalog.Triage => RunCardKind.Agent,
        _ => RunCardKind.System,
    };
}
