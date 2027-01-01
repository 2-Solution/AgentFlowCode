namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.UnitTests.TestDoubles;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the inference-system binding resolution in the workflow factory:
/// per-node binding, workflow default, registry default and the failure modes.
/// </summary>
public sealed class InferenceBindingResolutionTests
{
    private readonly WorkflowYamlParser parser = new();
    private readonly MafWorkflowFactory factory = new(new StubInferenceClientFactory());

    private static InferenceSystem System(string name, bool isDefault = false) => new()
    {
        Name = name,
        Type = "openai-compatible",
        BaseUrl = "http://localhost:9/v1",
        DefaultModel = "test-model",
        IsDefault = isDefault,
    };

    private WorkflowDefinitionModel Parse(string harness, string? nodeBinding = null, string? workflowDefault = null)
    {
        var lines = new List<string>
        {
            "kind: Workflow",
            "id: binding-test",
            "title: Binding test",
            "trigger:",
            "  kind: OnTaskCreated",
        };

        if (workflowDefault is not null)
        {
            lines.Add("inference:");
            lines.Add($"  default: {workflowDefault}");
        }

        lines.Add("actions:");
        lines.Add("  - kind: InvokeAgent");
        lines.Add("    id: worker");
        lines.Add("    title: Worker");
        lines.Add("    agent:");
        lines.Add("      name: worker");
        lines.Add("      role: implementer");
        lines.Add($"      harness: {harness}");
        if (nodeBinding is not null)
        {
            lines.Add($"      inference: {nodeBinding}");
        }

        return this.parser.Parse(string.Join('\n', lines));
    }

    [Fact]
    public void Build_StubHarness_WithoutAnyBinding_Succeeds()
    {
        var model = this.parser.Parse(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        var workflow = this.factory.Build(model, new InferenceResolution(new Dictionary<string, InferenceSystem>(), null));

        workflow.ShouldNotBeNull();
    }

    [Fact]
    public void Build_RealHarness_WithoutBinding_Throws()
    {
        var model = this.Parse("openai-compatible");

        var exception = Should.Throw<WorkflowInferenceException>(
            () => this.factory.Build(model, new InferenceResolution(new Dictionary<string, InferenceSystem>(), null)));
        exception.Message.ShouldContain("no inference system is bound");
    }

    [Fact]
    public void Build_NodeBindingResolvesToRegisteredSystem()
    {
        var model = this.Parse("openai-compatible", nodeBinding: "local-aipc");
        var resolution = new InferenceResolution(new Dictionary<string, InferenceSystem> { ["local-aipc"] = System("local-aipc") }, null);

        var workflow = this.factory.Build(model, resolution);

        workflow.ShouldNotBeNull();
    }

    [Fact]
    public void Build_UnknownNodeBinding_Throws()
    {
        var model = this.Parse("openai-compatible", nodeBinding: "nowhere");

        var exception = Should.Throw<WorkflowInferenceException>(
            () => this.factory.Build(model, new InferenceResolution(new Dictionary<string, InferenceSystem>(), null)));
        exception.Message.ShouldContain("not registered");
    }

    [Fact]
    public void Build_FallsBackToWorkflowDefaultThenRegistryDefault()
    {
        var registryDefault = System("registry-default", isDefault: true);
        var resolution = new InferenceResolution(new Dictionary<string, InferenceSystem> { ["registry-default"] = registryDefault }, registryDefault);

        this.factory.Build(this.Parse("openai-compatible"), resolution).ShouldNotBeNull();
        this.factory.Build(this.Parse("openai-compatible", workflowDefault: "registry-default"), resolution).ShouldNotBeNull();
        this.factory.Build(this.Parse("openai-compatible", nodeBinding: "registry-default", workflowDefault: "registry-default"), resolution).ShouldNotBeNull();
    }
}
