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
        model.Actions[0].Agent!.Role.ShouldBe("architect");
        model.Actions[0].Agent!.Harness.ShouldBe("stub");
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
        // Regression (issue #2): the AgentFlow default workflow loops a
        // "revise" back to the architect itself; the parser used to reject
        // that, which broke the seeded sample, the spec endpoint and with it
        // the workflow detail page.
        var model = this.parser.Parse(SampleWorkflows.AgentFlowDefault);

        var approval = model.Actions.Single(a => a.Id == "requirements-approval");
        approval.Question.ShouldNotBeNull();
        approval.Question.LoopTarget.ShouldBe("architect");
    }

    [Fact]
    public void Parse_AgentFlowDefaultSample_IsValid()
    {
        var model = this.parser.Parse(SampleWorkflows.AgentFlowDefault);

        model.Id.ShouldBe("agentflow-default");
        model.Actions.Count.ShouldBe(8);
    }

    // ------------------------------------------------------------ free text

    [Fact]
    public void Parse_WithoutChoices_ParsesFreeTextQuestion()
    {
        const string yaml = """
            kind: Workflow
            id: understanding
            title: Understanding first
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: What is your understanding of the requirements?
                  mode: ask
            """;

        var model = this.parser.Parse(yaml);

        var question = model.Actions.Single().Question.ShouldNotBeNull();
        question.Choices.ShouldBe([]);
        question.Default.ShouldBeEmpty();
        question.Mode.ShouldBe("ask");
        question.LoopChoice.ShouldBeNull();
        question.LoopTarget.ShouldBeNull();
        question.IsFreeText.ShouldBeTrue();
    }

    [Fact]
    public void Parse_FreeTextQuestion_WithoutModeDefaultsToAsk()
    {
        const string yaml = """
            kind: Workflow
            id: understanding
            title: Understanding first
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: What is your understanding of the requirements?
            """;

        this.parser.Parse(yaml).Actions.Single().Question!.Mode.ShouldBe("Ask");
    }

    [Theory]
    [InlineData("default", "default is only valid for a question with choices")]
    [InlineData("loop", "loop is only valid for a question with choices")]
    [InlineData("auto", "mode 'auto' requires choices with a default")]
    public void Parse_FreeTextQuestion_WithChoiceOnlyFeatures_IsRejected(string feature, string expectedFragment)
    {
        var featureYaml = feature switch
        {
            "default" => "default: approve",
            "loop" => "loop:\n        choice: revise\n        target: architect",
            _ => "mode: auto",
        };

        var yaml = $"""
            kind: Workflow
            id: understanding
            title: Understanding first
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: What is your understanding of the requirements?
                  {featureYaml}
            """;

        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));
        exception.Errors.ShouldContain(error => error.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Writer_RoundTripsFreeTextQuestion_WithoutSemanticLoss()
    {
        const string yaml = """
            kind: Workflow
            id: understanding
            title: Understanding first
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: What is your understanding of the requirements?
                  mode: ask
            """;

        var spec = WorkflowYamlWriter.ToSpec(this.parser.Parse(yaml));
        var reparsed = this.parser.Parse(WorkflowYamlWriter.Write(spec));

        var question = reparsed.Actions.Single().Question.ShouldNotBeNull();
        question.Prompt.ShouldBe("What is your understanding of the requirements?");
        question.Choices.ShouldBe([]);
        question.Default.ShouldBeEmpty();
        question.Mode.ShouldBe("ask");
        question.IsFreeText.ShouldBeTrue();
        spec.Nodes.Single().Question!.IsFreeText.ShouldBeTrue();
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

    // ------------------------------------------------------------- parallel

    [Fact]
    public void Parse_ParallelBlock_MapsBranchesWithAgents()
    {
        var model = this.parser.Parse(ParallelSample);

        model.Actions.Count.ShouldBe(3);
        var fork = model.Actions.Single(a => a.Id == "review-fork");
        fork.Kind.ShouldBe("Parallel");
        fork.IsParallel.ShouldBeTrue();
        fork.Agent.ShouldBeNull();
        fork.Branches.ShouldNotBeNull().Count.ShouldBe(2);

        var codeReview = fork.Branches![0].Single();
        codeReview.Kind.ShouldBe("InvokeAgent");
        codeReview.Agent!.Role.ShouldBe("code-reviewer");
        var securityReview = fork.Branches![1].Single();
        securityReview.Agent!.Role.ShouldBe("security-reviewer");
    }

    [Fact]
    public void Parse_ParallelBranchWithSelfLoop_AcceptsBranchInternalLoop()
    {
        var yaml = """
            kind: Workflow
            id: branch-loop
            title: Branch loop
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: implementer
                title: Implementer
                agent:
                  name: implementer
                  role: implementer
                  harness: stub
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: reviewer-a
                      title: Reviewer A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                      question:
                        prompt: Iterate?
                        choices: [done, again]
                        default: done
                        mode: auto
                        loop:
                          choice: again
                          target: reviewer-a
                          maxLoops: 2
                  - - kind: InvokeAgent
                      id: reviewer-b
                      title: Reviewer B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: stub
            """;

        var model = this.parser.Parse(yaml);
        var fork = model.Actions.Single(a => a.Id == "fork");
        var loop = fork.Branches![0].Single().Question!.LoopTarget.ShouldNotBeNull();
        loop.ShouldBe("reviewer-a");
    }

    [Theory]
    [InlineData("at least 2 branches", "too-few-branches")]
    [InlineData("must not define an agent or a question", "parallel-with-agent")]
    [InlineData("duplicated", "duplicate-ids")]
    [InlineData("references neither an earlier action nor the action itself", "cross-branch-loop")]
    [InlineData("at least one action", "empty-branch")]
    public void Parse_InvalidParallelBlock_CollectsErrors(string expectedFragment, string caseName)
    {
        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(InvalidParallelSamples[caseName]));
        exception.Errors.ShouldContain(error => error.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_TopLevelLoopTargetingBranchMember_IsRejected()
    {
        var yaml = """
            kind: Workflow
            id: escape-loop
            title: Escape loop
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: implementer
                title: Implementer
                agent:
                  name: implementer
                  role: implementer
                  harness: stub
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: reviewer-a
                      title: Reviewer A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                  - - kind: InvokeAgent
                      id: reviewer-b
                      title: Reviewer B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: stub
              - kind: InvokeAgent
                id: consolidate
                title: Consolidate
                agent:
                  name: consolidate
                  role: consolidate
                  harness: stub
                question:
                  prompt: Fix?
                  choices: [done, fix]
                  default: done
                  mode: ask
                  loop:
                    choice: fix
                    target: reviewer-a
                    maxLoops: 3
            """;

        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));
        exception.Errors.ShouldContain(error => error.Contains("consolidate") && error.Contains("loop.target"));
    }

    [Fact]
    public void Parse_AgentFlowDefaultSample_HasForkAndConsolidateLoop()
    {
        var model = this.parser.Parse(SampleWorkflows.AgentFlowDefault);

        var fork = model.Actions.Single(a => a.Id == "review-fork");
        fork.IsParallel.ShouldBeTrue();
        fork.Branches!.Select(b => b.Single().Id).ShouldBe(["code-review", "security-review"]);

        var consolidate = model.FindAction("consolidate").ShouldNotBeNull();
        consolidate.Question!.LoopTarget.ShouldBe("implementer");
        consolidate.Question.MaxLoops.ShouldBe(4); // five review rounds, as AgentFlow
        consolidate.Question.ByFindings.ShouldBeTrue();

        var gate = model.FindAction("requirements-approval").ShouldNotBeNull().Question!;
        gate.LoopFeedback.ShouldBeTrue();
        gate.MaxLoops.ShouldBe(3);
        model.FindAction("ready-for-pr").ShouldNotBeNull().Question!.Choices.ShouldBe(["approve"]);
    }

    // ------------------------------------------------- recommendation (ADR 0029)

    [Fact]
    public void Parse_WithRecommendedChoice_MapsItOntoTheQuestionSpec()
    {
        var model = this.parser.Parse(OptionQuestion(
            "      recommended: keep-legacy\n      freeText: true\n"));

        var question = model.Actions.Single().Question.ShouldNotBeNull();
        question.Choices.ShouldBe(["new-model", "keep-legacy"]);
        question.Recommended.ShouldBe("keep-legacy");
        question.AllowFreeText.ShouldBeTrue();
        question.Default.ShouldBe("new-model");
    }

    [Fact]
    public void Parse_ChoiceQuestionWithoutRecommended_HasNoRecommendation()
    {
        var question = this.parser.Parse(SampleWorkflows.ArchitectImplementerReviewer)
            .Actions.Single(a => a.Id == "code-reviewer").Question.ShouldNotBeNull();

        question.Recommended.ShouldBeNull();
        question.AllowFreeText.ShouldBeFalse();
    }

    [Fact]
    public void Parse_RecommendedWithUnknownChoice_IsRejectedTogetherWithOtherErrors()
    {
        var yaml = """
            kind: Workflow
            id: options
            title: Options
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: Which resolution?
                  choices: [keep-legacy, new-model]
                  recommended: rewrite
                  mode: ask
            """;

        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));
        exception.Errors.ShouldHaveSingleItem().ShouldBe(
            "action 'architect'.question.recommended 'rewrite' is not in choices.");
    }

    [Fact]
    public void Writer_RoundTripsRecommendedChoiceAndFreeTextFlag_WithoutSemanticLoss()
    {
        var model = this.parser.Parse(OptionQuestion(
            "      recommended: keep-legacy\n      freeText: true\n"));

        var spec = WorkflowYamlWriter.ToSpec(model);
        var questionSpec = spec.Nodes.Single().Question.ShouldNotBeNull();
        questionSpec.Recommended.ShouldBe("keep-legacy");
        questionSpec.AllowFreeText.ShouldBeTrue();

        var written = WorkflowYamlWriter.Write(spec);
        written.ShouldContain("recommended: keep-legacy");
        written.ShouldContain("freeText: true");

        var reparsed = this.parser.Parse(written).Actions.Single().Question.ShouldNotBeNull();
        reparsed.Recommended.ShouldBe("keep-legacy");
        reparsed.AllowFreeText.ShouldBeTrue();
        reparsed.Choices.ShouldBe(model.Actions.Single().Question!.Choices);
    }

    [Fact]
    public void AgentFlowDefaultSample_FileMatchesTheBuiltInSample()
    {
        // The sample exists twice on purpose (tests may not read files
        // outside the test project); keep both copies identical.
        var samplePath = SamplePath();
        File.Exists(samplePath).ShouldBeTrue($"missing sample {samplePath}");

        var file = this.parser.Parse(File.ReadAllText(samplePath));
        var sample = this.parser.Parse(SampleWorkflows.AgentFlowDefault);

        file.Id.ShouldBe(sample.Id);
        file.Actions.Count.ShouldBe(sample.Actions.Count);
        for (var i = 0; i < sample.Actions.Count; i++)
        {
            var fromFile = file.Actions[i].Question;
            var fromSample = sample.Actions[i].Question;

            file.Actions[i].Id.ShouldBe(sample.Actions[i].Id);
            (fromFile?.Prompt ?? string.Empty).ShouldBe(fromSample?.Prompt ?? string.Empty);
            (fromFile?.Choices ?? []).ShouldBe(fromSample?.Choices ?? []);
            (fromFile?.Recommended ?? string.Empty).ShouldBe(fromSample?.Recommended ?? string.Empty);
            (fromFile?.AllowFreeText ?? false).ShouldBe(fromSample?.AllowFreeText ?? false);
            (fromFile?.LoopChoice ?? string.Empty).ShouldBe(fromSample?.LoopChoice ?? string.Empty);
            (fromFile?.LoopTarget ?? string.Empty).ShouldBe(fromSample?.LoopTarget ?? string.Empty);
        }
    }

    [Fact]
    public void Parse_AgentFlowDefaultSample_ArchitectQuestion_IsAnOptionQuestionWithRecommendation()
    {
        var architect = this.parser.Parse(SampleWorkflows.AgentFlowDefault)
            .FindAction("architect").ShouldNotBeNull();

        // ADR 0029: the agent proposes the options and its recommendation;
        // the typed answer remains as the fallback.
        var question = architect.Question.ShouldNotBeNull();
        question.AgentChoices.ShouldBeTrue();
        question.AllowFreeText.ShouldBeTrue();
    }

    [Fact]
    public void Parse_AgentChoicesWithLoop_IsRejected()
    {
        var yaml = SampleWorkflows.ArchitectImplementerReviewer.Replace("mode: ask", "mode: ask\n      agentChoices: true");
        yaml.ShouldContain("agentChoices");

        var ex = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));

        ex.Errors.ShouldContain(e => e.Contains("agentChoices cannot be combined with question.loop"));
    }

    [Theory]
    [InlineData("mode: ask\n      byFindings: true\n      agentChoices: true", "byFindings cannot be combined with agentChoices")]
    [InlineData("mode: auto\n      byFindings: true", "byFindings needs mode ask or pause")]
    public void Parse_ByFindings_IsChecked(string question, string expected)
    {
        var yaml = SampleWorkflows.ArchitectImplementerReviewer.Replace("mode: ask", question);

        Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml)).Errors.ShouldContain(e => e.Contains(expected));
    }

    [Fact]
    public void Writer_ByFindingsAndLoopFeedback_RoundTrip()
    {
        var spec = WorkflowYamlWriter.ToSpec(this.parser.Parse(SampleWorkflows.AgentFlowDefault));

        var model = this.parser.Parse(WorkflowYamlWriter.Write(spec));

        model.FindAction("consolidate")!.Question!.ByFindings.ShouldBeTrue();
        model.FindAction("requirements-approval")!.Question!.LoopFeedback.ShouldBeTrue();
    }

    [Fact]
    public void Writer_AgentChoices_RoundTrips()
    {
        var spec = WorkflowYamlWriter.ToSpec(this.parser.Parse(SampleWorkflows.AgentFlowDefault));

        var question = this.parser.Parse(WorkflowYamlWriter.Write(spec)).FindAction("architect")!.Question!;

        question.AgentChoices.ShouldBeTrue();
        question.AllowFreeText.ShouldBeTrue();
        question.Choices.ShouldBeEmpty();
    }

    /// <summary>An option question with the given extra keys (indentation already applied).</summary>
    [Theory]
    [InlineData("recommended", "keep-legacy", "only valid for a question with choices")]
    [InlineData("freeText", "true", "freeText is only valid for a question with choices")]
    [InlineData("recommended", "keep-legacy", "only valid for a question with choices")]
    public void Parse_FreeTextQuestion_WithRecommendationOrFreeTextFlag_IsRejected(string key, string value, string expectedFragment)
    {
        // A free-text question (no choices) has neither a choice to
        // recommend nor a choice set a fallback could be measured against.
        // The key under test is the last question key; YAML is order-free.
        var yaml = $"""
            kind: Workflow
            id: understanding
            title: Understanding first
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: InvokeAgent
                id: architect
                title: Architect
                agent:
                  name: architect
                  role: architect
                  harness: stub
                question:
                  prompt: What is your understanding of the requirements?
                  mode: ask
                  {key}: {value}
            """;

        var exception = Should.Throw<WorkflowParseException>(() => this.parser.Parse(yaml));
        exception.Errors.ShouldContain(error => error.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    private string OptionQuestion(string extraKeys) =>
        $"""
        kind: Workflow
        id: options
        title: Options
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: architect
            title: Architect
            agent:
              name: architect
              role: architect
              harness: stub
            question:
              prompt: Which resolution?
              choices: [new-model, keep-legacy]
        {extraKeys.TrimEnd()}
              mode: ask
        """;

    /// <summary>Locates samples/ from the test run directory (bin/Debug/netX/ up to the repo root).</summary>
    private static string SamplePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? ".", "samples", "agentflow-default.yaml");
    }

    /// <summary>YAML snippets used by the parser tests.</summary>
    private static class SampleWorkflowsYaml
    {
        public const string Ask = AgentFlowCode.Application.SampleWorkflows.ArchitectImplementerReviewer;
    }

    private const string ParallelSample = """
        kind: Workflow
        id: parallel-review
        title: Parallel review
        trigger:
          kind: OnTaskCreated
        actions:
          - kind: InvokeAgent
            id: implementer
            title: Implementer
            agent:
              name: implementer
              role: implementer
              harness: stub
          - kind: Parallel
            id: review-fork
            title: Review Fork
            branches:
              - - kind: InvokeAgent
                  id: code-review
                  title: Code Review
                  agent:
                    name: code-reviewer
                    role: code-reviewer
                    harness: stub
              - - kind: InvokeAgent
                  id: security-review
                  title: Security Review
                  agent:
                    name: security-reviewer
                    role: security-reviewer
                    harness: stub
          - kind: InvokeAgent
            id: consolidate
            title: Consolidate
            agent:
              name: consolidate
              role: consolidate
              harness: stub
        """;

    private static readonly Dictionary<string, string> InvalidParallelSamples = new()
    {
        ["too-few-branches"] = """
            kind: Workflow
            id: too-few
            title: Too few
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: only-one
                      title: Only one
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
            """,
        ["parallel-with-agent"] = """
            kind: Workflow
            id: with-agent
            title: With agent
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: Parallel
                id: fork
                agent:
                  name: nope
                  role: code-reviewer
                  harness: stub
                branches:
                  - - kind: InvokeAgent
                      id: a
                      title: A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                  - - kind: InvokeAgent
                      id: b
                      title: B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: stub
            """,
        ["duplicate-ids"] = """
            kind: Workflow
            id: dup
            title: Dup
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: same
                      title: A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                  - - kind: InvokeAgent
                      id: same
                      title: B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: stub
            """,
        ["cross-branch-loop"] = """
            kind: Workflow
            id: cross
            title: Cross
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: reviewer-a
                      title: A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                      question:
                        prompt: Loop?
                        choices: [done, again]
                        default: done
                        mode: auto
                        loop:
                          choice: again
                          target: reviewer-b
                          maxLoops: 2
                  - - kind: InvokeAgent
                      id: reviewer-b
                      title: B
                      agent:
                        name: b
                        role: security-reviewer
                        harness: stub
            """,
        ["empty-branch"] = """
            kind: Workflow
            id: empty
            title: Empty
            trigger:
              kind: OnTaskCreated
            actions:
              - kind: Parallel
                id: fork
                branches:
                  - - kind: InvokeAgent
                      id: reviewer-a
                      title: A
                      agent:
                        name: a
                        role: code-reviewer
                        harness: stub
                  - []
            """,
    };
}
