namespace AgentFlowCode.UnitTests.WorkflowModeling;

using AgentFlowCode.Application;
using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for parsing and validating declarative workflow YAML.
/// </summary>
public sealed class WorkflowYamlParserTests
{
    private readonly WorkflowYamlParser parser = new();

    [Fact]
    public void Parse_WithValidDefinition_ReturnsModel()
    {
        var model = this.parser.Parse(SampleWorkflowsYaml.Ask);

        model.Kind.ShouldBe("Workflow");
        model.Id.ShouldBe("arch-impl-review");
        model.Title.ShouldBe("Architect -> Implementer -> Reviewer");
        model.Trigger.Kind.ShouldBe("OnTaskCreated");
        model.Actions.Count.ShouldBe(3);
        model.Actions[0].Agent.Role.ShouldBe("architect");
        model.Actions[0].Agent.Harness.ShouldBe("stub");
    }

    [Fact]
    public void Parse_WithQuestion_MapsQuestionSpec()
    {
        var model = this.parser.Parse(SampleWorkflowsYaml.Ask);

        var reviewer = model.Actions.Single(a => a.Id == "code-reviewer");
        var question = reviewer.Question.ShouldNotBeNull();
        question.Prompt.ShouldBe("Approve the implementation?");
        question.Choices.ShouldBe(["approve", "revise"]);
        question.Default.ShouldBe("approve");
        question.Mode.ShouldBe("ask");
        question.LoopChoice.ShouldBe("revise");
        question.LoopTarget.ShouldBe("implementer");
        question.MaxLoops.ShouldBe(3);
    }

    [Fact]
    public void Parse_WithSelfLoopTarget_AcceptsTheLoopBackToTheSameAction()
    {
        // Regression (issue #2): the AgentFlow default workflow has the
        // architect ask "plan ok?" and loop a "revise" back to itself; the
        // parser used to reject that, which broke the seeded sample, the
        // spec endpoint and with it the workflow detail page.
        var model = this.parser.Parse(SampleWorkflows.AgentFlowDefault);

        var architect = model.Actions.Single(a => a.Id == "architect");
        architect.Question.ShouldNotBeNull();
        architect.Question.LoopTarget.ShouldBe("architect");
    }

    [Fact]
    public void Parse_AgentFlowDefaultSample_IsValid()
    {
        var model = this.parser.Parse(SampleWorkflows.AgentFlowDefault);

        model.Id.ShouldBe("agentflow-default");
        model.Actions.Count.ShouldBe(7);
    }

    [Theory]
    [InlineData("kind: Pipeline\nactions: []", "kind")]
    [InlineData("kind: Workflow\nactions: []", "at least one action")]
    [InlineData("kind: Workflow\nactions:\n  - kind: InvokeAgent\n    id: a1\n    agent:\n      name: a\n      role: architect\n      harness: stub\n  - kind: InvokeAgent\n    id: a1\n    agent:\n      name: b\n      role: implementer\n      harness: stub", "duplicated")]
    [InlineData("kind: Workflow\nactions:\n  - kind: InvokeAgent\n    id: a1\n    agent:\n      name: a\n      role: architect\n      harness: stub\n    question:\n      prompt: ok?\n      choices: [approve]\n      mode: sometimes", "mode")]
    [InlineData("kind: Workflow\nactions:\n  - kind: InvokeAgent\n    id: a1\n    agent:\n      name: a\n      role: architect\n      harness: stub\n    question:\n      prompt: ok?\n      choices: [approve]\n      default: reject", "default")]
    [InlineData("kind: Workflow\nactions:\n  - kind: InvokeAgent\n    id: a1\n    agent:\n      name: a\n      role: architect\n      harness: stub\n    question:\n      prompt: ok?\n      choices: [approve]\n      loop:\n        choice: approve\n        target: nowhere", "loop.target")]
    public void Parse_WithInvalidDefinition_CollectsErrors(string yaml, string expectedFragment)
    {
        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));
        exception.Errors.ShouldContain(error => error.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_WithMalformedYaml_ThrowsParseException()
    {
        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse("action: [unclosed"));
        exception.Errors.ShouldContain(e => e.Contains("could not be parsed"));
    }

    [Fact]
    public void Parse_WithEmptyYaml_ThrowsParseException()
    {
        Should.Throw<WorkflowParseException>(() => this.parser.Parse(string.Empty));
    }

    /// <summary>YAML snippets used by the parser tests.</summary>
    private static class SampleWorkflowsYaml
    {
        public const string Ask = AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer;
    }
}
