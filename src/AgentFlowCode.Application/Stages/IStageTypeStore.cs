namespace AgentFlowCode.Application.Stages;

using AgentFlowCode.Domain;

/// <summary>The stage types of all projects (ADR 0063).</summary>
public interface IStageTypeStore
{
    /// <summary>On the way to production. The first call makes the usual ones and gives every stage its type.</summary>
    Task<IReadOnlyList<StageType>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>The stages of all projects.</summary>
    Task<IReadOnlyList<ProjectStage>> ListStagesAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds or changes one; its stages follow when it becomes production or stops being it.</summary>
    Task SaveAsync(StageType type, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public static class StageTypes
{
    public static IReadOnlyList<StageType> Usual() =>
    [
        new() { Name = "Development", Order = 1 }, new() { Name = "Test", Order = 2 }, new() { Name = "Production", Order = 3, IsProduction = true },
    ];

    /// <summary>
    /// The type a stage without one gets, by its name. Never one that would change whether it is production:
    /// the rules of a stage must not get weaker on their own.
    /// </summary>
    public static StageType? Fitting(ProjectStage stage, IReadOnlyList<StageType> types)
    {
        var name = stage.Name.Trim();
        var same = types.Where(t => t.Kind == stage.Kind).OrderBy(t => t.Order).ToList();
        return same.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? same.FirstOrDefault(t => name.Length >= 3 && (t.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) || name.StartsWith(t.Name, StringComparison.OrdinalIgnoreCase)))
            ?? same.FirstOrDefault(t => name.StartsWith("dev", StringComparison.OrdinalIgnoreCase) && t.Name.StartsWith("dev", StringComparison.OrdinalIgnoreCase))
            ?? same.LastOrDefault(); // The one next to production is the careful guess.
    }
}
