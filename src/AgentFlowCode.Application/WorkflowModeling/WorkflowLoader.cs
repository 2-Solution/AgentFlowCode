namespace AgentFlowCode.Application.WorkflowModeling;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Result of loading and validating a declarative workflow definition.
/// </summary>
/// <param name="Model">Validated definition model.</param>
/// <param name="Graph">Renderable graph model for the UI.</param>
/// <param name="Workflow">Executable Microsoft Agent Framework workflow.</param>
public sealed record WorkflowLoadResult(
    WorkflowDefinitionModel Model,
    WorkflowGraph Graph,
    Workflow Workflow);

/// <summary>
/// Loads a declarative workflow YAML: parse + validate, build the graph model
/// the UI renders, and build the executable MAF workflow (loader decision:
/// docs/adr/0002-declarative-yaml-format.md).
/// </summary>
public sealed class WorkflowLoader
{
    private readonly IStepTypeStore? stepTypes;

    public WorkflowLoader(IMafWorkflowFactory workflowFactory, IStepTypeStore? stepTypes = null)
    {
        this.WorkflowFactory = workflowFactory;
        this.stepTypes = stepTypes;
    }

    /// <summary>The factory used to build the executable MAF workflow.</summary>
    public IMafWorkflowFactory WorkflowFactory { get; }

    /// <summary>Parses, validates and builds the executable workflow with the given inference bindings.</summary>
    public WorkflowLoadResult Load(string yaml, InferenceResolution? inference = null, RunDossier? dossier = null)
    {
        var model = new WorkflowYamlParser().Parse(yaml);
        var graph = WorkflowGraphBuilder.Build(model);
        var workflow = this.WorkflowFactory.Build(model, inference, dossier);

        return new WorkflowLoadResult(model, graph, workflow);
    }

    /// <summary>Parse + validate only, without building the MAF workflow.</summary>
    public (WorkflowDefinitionModel Model, WorkflowGraph Graph) Validate(string yaml)
    {
        var model = new WorkflowYamlParser().Parse(yaml);
        return (model, WorkflowGraphBuilder.Build(model));
    }

    /// <summary>Like <see cref="Validate"/>, and whether the own step types it uses are there and fit (ADR 0066).</summary>
    public async Task<(WorkflowDefinitionModel Model, WorkflowGraph Graph)> CheckAsync(string yaml, Guid? projectId, CancellationToken cancellationToken)
    {
        var found = this.Validate(yaml);
        var results = found.Model.Actions.Any(a => a.System?.Uses is not null || a.Flow.Cases.Any(c => c.When == DecisionSubject.Result));
        return results && this.stepTypes is not null && OwnStepTypes.Check(found.Model, await this.stepTypes.ListAsync(cancellationToken), projectId) is { Count: > 0 } errors
            ? throw new WorkflowParseException(errors) : found;
    }
}
