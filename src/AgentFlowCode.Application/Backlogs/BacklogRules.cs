namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Application.WorkflowModeling;

public enum BacklogAct
{
    /// <summary>Order, wave, dependencies, labels, person or agents, workflow.</summary>
    Plan,

    State,

    Comment,
}

/// <summary>Who changes something: a step of a run with the items it was started for, or a person.</summary>
/// <param name="Step">Type of the step (<see cref="StepCatalog"/>), or null for a person.</param>
/// <param name="Name">Id of the step or name of the person, for the record.</param>
public sealed record BacklogActor(string? Step, string Name, Guid? RunId, IReadOnlyCollection<Guid> Items);

/// <summary>
/// What a step may do with a backlog, in one place (ADR 0045). A step type that
/// is not listed may do nothing. No agent holds a token or an address of the
/// tracker; agents only propose, and the system acts within these rules.
/// </summary>
public static class BacklogRules
{
    private static readonly Dictionary<string, BacklogAct[]> Allowed = new()
    {
        [StepCatalog.Triage] = [BacklogAct.Plan],
        [StepCatalog.ApplyPlan] = [BacklogAct.Plan],
        [StepCatalog.UpdateTicket] = [BacklogAct.State, BacklogAct.Comment],
        [AgentTool.Comment] = [BacklogAct.Comment], // A step with this tool (ADR 0067).
    };

    /// <summary>Why it is refused, or null.</summary>
    public static string? WhyNot(BacklogActor actor, BacklogAct act, Guid itemId) =>
        actor.Step is null ? act == BacklogAct.Comment ? "a person comments in the tracker" : null
        : !(Allowed.GetValueOrDefault(actor.Step) ?? []).Contains(act) ? $"a step of the type '{actor.Step}' may not change this ({act})"
        : !actor.Items.Contains(itemId) ? "the run was not started for this item"
        : null;
}
