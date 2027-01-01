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
    public WorkflowLoader(IMafWorkflowFactory workflowFactory)
    {
        this.WorkflowFactory = workflowFactory;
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
}
