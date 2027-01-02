namespace AgentFlowCode.UnitTests.WorkflowModeling;

using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>The file of a step type, and how a workflow names one (issue #90, ADR 0066).</summary>
public sealed class OwnStepTypesTests
{
    private const string Count = "kind: Step\nid: count\ninputs: [{ name: size, type: number, required: true }]\nresults: [{ name: lines, type: number }]\nscript: echo";
    private const string Look = "kind: Step\nid: look\nduties: Look at it.";

    [Fact]
    public void File_StaysTheSame_WhenItIsWrittenAgain()
    {
        var type = StepDefinition.Parse("""
            kind: Step
            id: rate
            title: Rate it
            icon: M3 9h12
            inputs:
              - { name: size, label: How big, type: choice, choices: [small, big], default: big }
            results: [{ name: risk, type: number }]
            script: |
              #!/bin/bash
              echo "a: b"

              echo done
            ask: How risky?
            keys: [STEP_TOKEN]
            needs: [gpu]
            timeoutMinutes: 30
            """);

        var again = StepDefinition.Parse(type.ToYaml());

        again.ToYaml().ShouldBe(type.ToYaml());
        again.Script.ShouldBe("#!/bin/bash\necho \"a: b\"\n\necho done");
        (again.Inputs[0].Label, again.Inputs[0].Default, again.TimeoutMinutes, again.HasOwnIcon).ShouldBe(("How big", "big", 30, true));
    }

    [Theory]
    [InlineData("script: a\nduties: b", "either")]
    [InlineData("title: x", "either")]
    [InlineData("script: a\nafter: b", "'ask'")]
    [InlineData("script: a\nask: b", "'results'")]
    [InlineData("script: a\nkeys: [ConnectionStrings__Main]", "STEP_")]
    [InlineData("script: a\nkeys: [PATH]", "STEP_")]
    [InlineData("script: a\ntimeoutMinutes: 999", "240")]
    [InlineData("script: a\ninputs: [{ name: a }, { name: a }]", "a name of its own")]
    [InlineData("script: a\ninputs: [{ name: 'x; rm' }]", "small letters")]
    [InlineData("script: a\ninputs: [{ name: a, type: number, default: many }]", "'a' takes a number")]
    [InlineData("script: a\ninputs: [{ name: a, type: choice }]", "choices")]
    [InlineData("script: a\nicon: '\"/><script>'", "icon")]
    [InlineData("script: [", "line")]
    [InlineData("script: a\nsomething: b", "something")]
    public void WhatIsWrong_IsSaid(string rest, string reason) =>
        string.Join('\n', Should.Throw<WorkflowParseException>(() => StepDefinition.Parse("kind: Step\nid: a\n" + rest)).Errors).ShouldContain(reason);

    [Theory]
    [InlineData("<svg><path d=\"M3 9h12\"/><path fill='none' d='M9 3v12'/></svg>", "M3 9h12 M9 3v12")]
    [InlineData("<svg><script>alert(1)</script><path d=\"M3 9h12\" onload=\"x()\"/></svg>", "M3 9h12")]
    [InlineData("<svg><path d=\"javascript:alert(1)\"/></svg>", null)]
    [InlineData("<svg><circle r='3'/></svg>", null)]
    public void Icon_IsOnlyTheLinesOfAnSvg(string svg, string? icon) => StepDefinition.IconOf(svg).ShouldBe(icon);

    [Theory]
    [InlineData("uses: count@1, with: { size: 3 }", null)]
    [InlineData("uses: count@1", "'size' is missing")]
    [InlineData("uses: count@1, with: { size: big }", "takes a number")]
    [InlineData("uses: count@1, with: { size: 3, other: 1 }", "no field 'other'")]
    [InlineData("uses: count@2, with: { size: 3 }", "no step type 'count@2'")]
    [InlineData("uses: count@1, with: { size: '${first.lines}' }", null)]
    [InlineData("uses: count@1, with: { size: '${first.words}' }", "no own step has the result 'first.words'")]
    [InlineData("uses: look@1", "'harness' says which one")]
    [InlineData("uses: look@1, harness: claude", null)]
    [InlineData("uses: count@1, harness: claude, with: { size: 3 }", "leave 'harness' out")]
    [InlineData("uses: theirs@1", "belongs to another project")]
    public void Workflow_FitsTheTypesItUses(string step, string? problem)
    {
        var project = Guid.NewGuid();
        List<StepTypeVersion> types =
        [
            new() { Key = "count", Number = 1, Yaml = Count }, new() { Key = "look", Number = 1, Yaml = Look },
            new() { Key = "theirs", Number = 1, Yaml = "kind: Step\nid: theirs\nscript: echo", ProjectId = Guid.NewGuid() },
        ];

        var errors = OwnStepTypes.Check(Flow($"  - {{ kind: Step, id: it, {step} }}"), types, project);

        if (problem is null)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors.ShouldHaveSingleItem().ShouldContain(problem);
        }
    }

    [Fact]
    public void Editor_KeepsAnOwnStep()
    {
        var model = Flow("  - { kind: Step, id: it, uses: look@1, harness: codex, with: { a: b }, onFailure: first, maxLoops: 2 }");

        var again = new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(WorkflowYamlWriter.ToSpec(model))).Actions[1].System!;

        (again.Uses, again.Harness, again.OnFailure, again.MaxLoops, again.With!["a"]).ShouldBe(("look@1", "codex", "first", 2, "b"));
    }

    [Fact]
    public void Designer_AddsAnOwnStep_BehindAnyOther()
    {
        var spec = WorkflowYamlWriter.ToSpec(Flow(string.Empty));

        var node = StepCatalog.Insert(spec, StepDefinition.Parse(Look), 1, "first");

        (spec.Nodes[1].Id, node.System!.Uses, node.System.Harness).ShouldBe(("look", "look@1", "claude"));
        StepCatalog.TypeOf(node)!.Key.ShouldBe("own:look@1");
        StepCatalog.NextFor(spec, node.Id).ShouldNotBeEmpty();
        OwnStepTypes.Check(new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(spec)), [new() { Key = "look", Number = 1, Yaml = Look }, new() { Key = "count", Number = 1, Yaml = Count }], null).ShouldBeEmpty();
    }

    private static WorkflowDefinitionModel Flow(string step) => new WorkflowYamlParser().Parse($"""
        kind: Workflow
        id: own
        title: Own
        trigger:
          kind: OnTaskCreated
        actions:
          - {"{"} kind: Step, id: first, uses: count@1, with: {"{"} size: 1 {"}"} {"}"}
        {step}
        """);
}
