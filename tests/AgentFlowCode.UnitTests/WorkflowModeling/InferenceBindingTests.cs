namespace AgentFlowCode.UnitTests.WorkflowModeling;

using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the <c>inference:</c> YAML extension (workflow default binding
/// and per-node <c>agent.inference</c> bindings) and for round-tripping the
/// structured spec through the YAML writer.
/// </summary>
public sealed class InferenceBindingTests
{
    private readonly WorkflowYamlParser parser = new();

    [Fact]
    public void Parse_WithInferenceDefault_MapsDefaultBinding()
    {
        var model = this.parser.Parse(YamlWith(inferenceDefault: "local-aipc"));

        model.InferenceDefault.ShouldBe("local-aipc");
    }

    [Fact]
    public void Parse_WithPerNodeInference_MapsNodeBindings()
    {
        var model = this.parser.Parse(YamlWith(
            inferenceDefault: "local-aipc",
            architectInference: "fast-inference"));

        model.FindAction("architect")!.Agent!.InferenceSystem.ShouldBe("fast-inference");
        model.FindAction("implementer")!.Agent!.InferenceSystem.ShouldBeNull();
    }

    [Fact]
    public void Parse_WithoutInferenceSection_DefaultsToNull()
    {
        var model = this.parser.Parse(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);

        model.InferenceDefault.ShouldBeNull();
        model.Actions.ShouldAllBe(a => a.Agent!.InferenceSystem == null);
    }

    [Theory]
    [InlineData("inference:\n  default: \"\"\nactions: []", "inference.default")]
    [InlineData("inference:\n  default: \"  \"\nactions: []", "inference.default")]
    [InlineData("actions:\n  - kind: InvokeAgent\n    id: a1\n    agent:\n      name: a\n      role: architect\n      harness: stub\n      inference: \"\"", "agent.inference")]
    public void Parse_WithEmptyBinding_CollectsError(string yaml, string expectedFragment)
    {
        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));
        exception.Errors.ShouldContain(error => error.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Writer_RoundTripsSpecThroughParser_WithoutSemanticLoss()
    {
        var model = this.parser.Parse(YamlWith(
            inferenceDefault: "local-aipc",
            architectInference: "fast-inference"));
        var spec = WorkflowYamlWriter.ToSpec(model);

        var yaml = WorkflowYamlWriter.Write(spec);
        var reparsed = this.parser.Parse(yaml);

        reparsed.Id.ShouldBe(model.Id);
        reparsed.Title.ShouldBe(model.Title);
        reparsed.Description.ShouldBe(model.Description);
        reparsed.Trigger.Kind.ShouldBe(model.Trigger.Kind);
        reparsed.InferenceDefault.ShouldBe(model.InferenceDefault);
        reparsed.Actions.Count.ShouldBe(model.Actions.Count);
        for (var i = 0; i < model.Actions.Count; i++)
        {
            var expected = model.Actions[i];
            var actual = reparsed.Actions[i];
            actual.Id.ShouldBe(expected.Id);
            actual.Title.ShouldBe(expected.Title);
            actual.Agent!.Name.ShouldBe(expected.Agent!.Name);
            actual.Agent!.Role.ShouldBe(expected.Agent!.Role);
            actual.Agent!.Harness.ShouldBe(expected.Agent!.Harness);
            actual.Agent!.InferenceSystem.ShouldBe(expected.Agent!.InferenceSystem);
            actual.Question?.Prompt.ShouldBe(expected.Question?.Prompt);
            actual.Question?.Choices.ShouldBe(expected.Question?.Choices ?? []);
            actual.Question?.Mode.ShouldBe(expected.Question?.Mode);
            actual.Question?.LoopChoice.ShouldBe(expected.Question?.LoopChoice);
            actual.Question?.LoopTarget.ShouldBe(expected.Question?.LoopTarget);
            (actual.Question?.MaxLoops ?? 0).ShouldBe(expected.Question?.MaxLoops ?? 0);
        }
    }

    [Fact]
    public void Spec_DerivesSequenceAndLoopEdges()
    {
        var model = this.parser.Parse(AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer);
        var spec = WorkflowYamlWriter.ToSpec(model);

        spec.Edges.ShouldContain(e => e.From == "architect" && e.To == "implementer" && !e.IsLoop);
        spec.Edges.ShouldContain(e => e.From == "implementer" && e.To == "code-reviewer" && !e.IsLoop);
        spec.Edges.ShouldContain(e => e.From == "code-reviewer" && e.To == "implementer" && e.IsLoop && e.Label == "revise");
    }

    private static string YamlWith(
        string? inferenceDefault = null,
        string? architectInference = null)
    {
        var inferenceSection = inferenceDefault is null ? string.Empty : $"inference:\n  default: {inferenceDefault}\n";
        var architectInferenceLine = architectInference is null ? string.Empty : $"      inference: {architectInference}\n";

        return $"""
            kind: Workflow
            id: inference-sample
            title: Inference sample
            trigger:
              kind: OnTaskCreated
            {inferenceSection}actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
            {architectInferenceLine}  - kind: InvokeAgent
                id: implementer
                title: Implementer
                agent:
                  name: implementer
                  role: implementer
                  harness: stub
            """;
    }
}
