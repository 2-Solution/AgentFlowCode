namespace AgentFlowCode.Application.WorkflowModeling;

using AgentFlowCode.Domain;

public interface IStepTypeStore
{
    /// <summary>All versions, the newest of each type first.</summary>
    Task<IReadOnlyList<StepTypeVersion>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>False when somebody else saved this version already.</summary>
    Task<bool> AddAsync(StepTypeVersion version, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}

/// <summary>Brings a workflow and the step types it uses together (ADR 0066).</summary>
public static class OwnStepTypes
{
    public static IEnumerable<WorkflowAction> StepsOf(WorkflowDefinitionModel model) => model.Actions.Where(a => a.System?.Uses is not null);

    /// <summary>The types a workflow uses, as it names them; one that is not there is left out.</summary>
    public static async Task<IReadOnlyDictionary<string, StepDefinition>> ForAsync(IStepTypeStore? store, WorkflowDefinitionModel model, CancellationToken cancellationToken) =>
        store is null || !StepsOf(model).Any() ? new Dictionary<string, StepDefinition>()
            : Pick(model, await store.ListAsync(cancellationToken)).ToDictionary(t => t.Key, t => StepDefinition.Parse(t.Value.Yaml));

    /// <summary>What does not fit between a workflow and the types it uses.</summary>
    public static IReadOnlyList<string> Check(WorkflowDefinitionModel model, IReadOnlyList<StepTypeVersion> all, Guid? projectId)
    {
        var errors = new List<string>();
        var found = Pick(model, all);
        var types = found.ToDictionary(t => t.Key, t => StepDefinition.Parse(t.Value.Yaml));
        foreach (var step in StepsOf(model))
        {
            var uses = step.System!.Uses!;
            if (!types.TryGetValue(uses, out var type))
            {
                errors.Add($"step '{step.Id}': there is no step type '{uses}'.");
                continue;
            }

            // The newest version says for whom the type is.
            if (all.First(v => v.Key == type.Id).ProjectId is { } only && only != projectId)
            {
                errors.Add($"step '{step.Id}': the step type '{type.Id}' belongs to another project.");
            }

            if (type.IsAgent != step.System.Harness is not null)
            {
                errors.Add($"step '{step.Id}': {(type.IsAgent ? "an agent does this step: 'harness' says which one." : "no agent does this step: leave 'harness' out.")}");
            }

            errors.AddRange(type.ProblemsOf(step.System.With ?? new Dictionary<string, string>()).Select(p => $"step '{step.Id}': {p}"));
        }

        StepResult? ResultOf(string name) => name.Split('.', 2) is [var id, var result] && model.Actions.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.System?.Uses is { } uses
            ? types.GetValueOrDefault(uses)?.Results.FirstOrDefault(r => r.Name == result) : null;
        foreach (var (step, name) in StepsOf(model).SelectMany(s => s.System!.With?.Values.SelectMany(v => StepReference.In(v)).Select(n => (s, n)) ?? []))
        {
            if (ResultOf(name) is null)
            {
                errors.Add($"step '{step.Id}': no own step has the result '{name}'.");
            }
        }

        foreach (var (step, way) in model.Actions.SelectMany(a => a.Flow.Cases.Where(c => c.When == DecisionSubject.Result).Select(c => (a, c))))
        {
            var parts = way.Is.Split('=', 2);
            if (ResultOf(parts[0].Trim()) is not { } result)
            {
                errors.Add($"decision '{step.Id}': no own step has the result '{parts[0].Trim()}'.");
            }
            else if (StepValue.Read(result.Type, parts[1]) is null)
            {
                errors.Add($"decision '{step.Id}': '{parts[1].Trim()}' is no {result.Type}, as the result '{parts[0].Trim()}' is.");
            }
        }

        return errors;
    }

    private static Dictionary<string, StepTypeVersion> Pick(WorkflowDefinitionModel model, IReadOnlyList<StepTypeVersion> all) =>
        StepsOf(model).Select(s => s.System!.Uses!).Distinct()
            .Select(u => (Uses: u, Version: StepUse.Parse(u) is { } use ? all.FirstOrDefault(v => v.Key == use.Key && v.Number == use.Version) : null))
            .Where(f => f.Version is not null).ToDictionary(f => f.Uses, f => f.Version!);
}
