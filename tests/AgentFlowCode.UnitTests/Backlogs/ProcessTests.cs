namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Application.Processes;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>Processes as files (issue #54, ADR 0068).</summary>
public sealed class ProcessTests
{
    private const string Good = """
        kind: Process
        id: p
        states:
          - { id: a, is: open }
          - { id: b, is: inProgress, by: workflow, workflows: { Bug: hotfix, "*": build }, then: c }
          - { id: c, is: done }
        moves:
          - { from: a, to: b, rules: [described], auto: true }
        rhythm: { days: 14, starts: 2027-01-04 }
        """;

    [Fact]
    public void Templates_AreGood_AndStayTheSameWhenWritten()
    {
        // The rules of the coding part are not needed by any of them.
        var rules = new ProcessRules([new TicketRules()]);

        ProcessTemplates.All.Count.ShouldBe(6);
        foreach (var process in ProcessTemplates.All.Select(y => ProcessDefinition.Parse(y, rules.WhyNoRule)))
        {
            ProcessDefinition.Parse(process.ToYaml()).ToYaml().ShouldBe(process.ToYaml());
            process.Description.ShouldNotBeEmpty();
        }
    }

    [Theory]
    [InlineData("is: done", "is: open", "must be the end")]
    [InlineData("then: c", "then: x", "'x' is no other state")]
    [InlineData(", then: c", "", "'then' says where")]
    [InlineData("[described]", "[]", "automatic move needs a rule")]
    [InlineData("[described]", "[approved]", "automatic move needs a rule")]
    [InlineData("[described]", "[green]", "no rule 'green'")]
    [InlineData("[described]", "['described:x']", "takes no value")]
    [InlineData("to: b", "to: x", "both must be states")]
    [InlineData("is: inProgress", "is: busy", "'is' is one of: open, inProgress, done, closed")]
    [InlineData("days: 14", "days: 0", "rhythm needs days")]
    [InlineData("kind: Process", "kind: Workflow", "kind must be")]
    public void WhatIsWrong_IsSaid(string from, string to, string expected) =>
        Should.Throw<WorkflowParseException>(() => ProcessDefinition.Parse(Good.Replace(from, to, StringComparison.Ordinal), new ProcessRules([new TicketRules()]).WhyNoRule))
            .Errors.ShouldContain(e => e.Contains(expected));

    [Fact]
    public void AutomaticMoves_ThatLeadBack_AreRefused() =>
        Should.Throw<WorkflowParseException>(() => ProcessDefinition.Parse("""
            kind: Process
            id: p
            states: [{ id: a, is: open }, { id: b, is: open }, { id: c, is: done }]
            moves: [{ from: a, to: b, rules: [described], auto: true }, { from: b, to: a, rules: [described], auto: true }]
            """)).Errors.ShouldContain(e => e.Contains("back to itself"));

    [Fact]
    public void States_ChooseTheWorkflowByTicketType_AndFollowTheTracker()
    {
        var process = ProcessDefinition.Parse(Good);

        process.Find("b")!.WorkflowFor("bug").ShouldBe("hotfix");
        process.Find("b")!.WorkflowFor("Story").ShouldBe("build");
        ProcessDesk.PhaseOf(process, new BacklogItem { State = BacklogItemState.InProgress }).Id.ShouldBe("b");
        ProcessDesk.PhaseOf(process, new BacklogItem { State = BacklogItemState.Closed }).Id.ShouldBe("c"); // Closed is an end like done.
        ProcessDesk.PhaseOf(process, new BacklogItem { Phase = "b", PhaseSeen = BacklogItemState.Open, State = BacklogItemState.Open }).Id.ShouldBe("b"); // The tracker could not be changed.
        ProcessDesk.PhaseOf(process, new BacklogItem { Phase = "b", PhaseSeen = BacklogItemState.InProgress, State = BacklogItemState.Done }).Id.ShouldBe("c"); // Somebody moved it there.
        ProcessDesk.PhaseOf(process, new BacklogItem { Phase = "gone", State = BacklogItemState.Open }).Id.ShouldBe("a");
    }

    /// <summary>The published schema names every field a file can have.</summary>
    [Fact]
    public void Schema_KnowsEveryField()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "AgentFlowCode.slnx")))
        {
            directory = directory.Parent;
        }

        using var schema = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(directory.FullName, "docs", "schemas", "process.schema.json")));
        static string[] Names(System.Text.Json.JsonElement e) => [.. e.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order()];
        static string[] Fields(string type) => [.. typeof(ProcessDefinition).GetNestedType(type, System.Reflection.BindingFlags.NonPublic)!.GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).Order()];
        var root = schema.RootElement;

        Names(root).ShouldBe(Fields("Dto"));
        Names(root.GetProperty("properties").GetProperty("states").GetProperty("items")).ShouldBe(Fields("StateDto"));
        Names(root.GetProperty("properties").GetProperty("moves").GetProperty("items")).ShouldBe(Fields("MoveDto"));
        Names(root.GetProperty("properties").GetProperty("rhythm")).ShouldBe(Fields("RhythmDto"));
    }

    [Fact]
    public void Cycles_AreCounted()
    {
        var rhythm = ProcessDefinition.Parse(Good).Rhythm!;

        new[] { "2027-01-03", "2027-01-04", "2027-01-17", "2027-01-18" }.Select(d => rhythm.CycleOf(DateOnly.Parse(d, System.Globalization.CultureInfo.InvariantCulture))).ShouldBe([0, 1, 1, 2]);
        rhythm.Cycle(2).ShouldBe((new DateOnly(2027, 1, 18), new DateOnly(2027, 1, 31)));
    }
}

/// <summary>The checks that come along are good step types (issue #69).</summary>
public sealed class RecurringTemplateTests
{
    [Fact]
    public void Checks_SayWhetherThereIsWork()
    {
        foreach (var template in RecurringTemplates.All)
        {
            var type = StepDefinition.Parse(RecurringTemplates.CheckOf(template.CheckId)!.Yaml);
            (type.Id, type.IsAgent, type.Keys.Count).ShouldBe((template.CheckId, false, 0));
            type.Results.ShouldContain(r => r.Name == RecurringDesk.WorkResult && r.Type == StepValue.YesNo);
            RecurringDesk.WhyNot(new RecurringWork { Title = template.Title, On = template.On, Cron = template.Cron }).ShouldBeNull();
        }
    }
}
