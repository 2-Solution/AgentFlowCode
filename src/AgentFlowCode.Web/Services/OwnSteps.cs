namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.WorkflowModeling;

public sealed record OwnStep(StepDefinition Type, int Version, Guid? ProjectId)
{
    public string Key => StepCatalog.OwnPrefix + new StepUse(this.Type.Id, this.Version);
}

/// <summary>The step types people made (ADR 0066), for the designer: what can be added, and what a step in a workflow names.</summary>
public sealed class OwnSteps
{
    public static readonly OwnSteps None = new([], null);

    private readonly Dictionary<string, OwnStep> all = [];

    private OwnSteps(IEnumerable<StepTypeDto> types, Guid? projectId)
    {
        foreach (var type in types)
        {
            foreach (var version in type.Versions)
            {
                try
                {
                    var step = new OwnStep(StepDefinition.Parse(version.Yaml), version.Number, type.ProjectId);
                    this.all[step.Key] = step;
                }
                catch (WorkflowParseException)
                {
                    // Written by a later version of AgentFlowCode; it cannot be offered here.
                }
            }
        }

        this.Newest = [.. this.all.Values.Where(s => s.ProjectId is null || s.ProjectId == projectId).GroupBy(s => s.Type.Id).Select(g => g.MaxBy(s => s.Version)!).OrderBy(s => s.Type.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>What a workflow of the project can get, in its newest version.</summary>
    public IReadOnlyList<OwnStep> Newest { get; }

    public OwnStep? Find(string? key) => key is null ? null : this.all.GetValueOrDefault(key);

    public OwnStep? Of(SystemSpec? step) => step?.Uses is { } uses ? this.Find(StepCatalog.OwnPrefix + uses) : null;

    public static OwnSteps For(StepTypesResponse? types, Guid? projectId) => types is null ? None : new(types.Types, projectId);
}
