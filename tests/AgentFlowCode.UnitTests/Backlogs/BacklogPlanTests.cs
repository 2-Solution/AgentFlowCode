namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>What a triage may propose, and who may change a backlog (issues #27 and #40).</summary>
public sealed class BacklogPlanTests
{
    private readonly List<BacklogItem> items = [.. Enumerable.Range(1, 4).Select(i => new BacklogItem { ExternalId = $"#{i}", Title = $"Item {i}" })];

    private (IReadOnlyList<PlanEntry> Entries, IReadOnlyList<string> Notes) Read(string json) =>
        BacklogPlan.Read(json, this.items, [new WorkflowDefinition { Name = "Quick fix" }]);

    [Fact]
    public void Plan_TakesWhatATriageMaySay_AndNotesTheRest()
    {
        var (entries, notes) = this.Read(
            """
            {"items":[
              {"item":"#2","wave":1,"by":"person","workflow":"quick FIX","labels":["needs talk","a;b"],"title":"Renamed","state":"closed"},
              {"item":"#1","wave":2,"dependsOn":["#2","#99"],"workflow":"unknown"},
              {"item":"#99","wave":1},{"item":"#1","wave":1}
            ]}
            """);

        entries.Select(e => (e.Item, e.Wave, e.By)).ShouldBe([("#2", 1, BacklogWorker.Person), ("#1", 2, BacklogWorker.Agents)]);
        entries[0].Title.ShouldBe("Item 2");
        entries[0].WorkflowId.ShouldNotBeNull();
        entries[0].Labels.ShouldBe(["needs-talk", "a-b"]);
        entries[1].DependsOn.ShouldBe([this.items[1].Id]);
        notes.ShouldContain("Refused: a triage may not change 'title' of #2.");
        notes.ShouldContain("Refused: a triage may not change 'state' of #2.");
        notes.Count(n => n.Contains("is not an item of this run", StringComparison.Ordinal)).ShouldBe(2);
        notes.ShouldContain(n => n.StartsWith("#4 is not part of the plan", StringComparison.Ordinal));
    }

    [Fact]
    public void Plan_CanAlwaysBeWorkedOff()
    {
        var (entries, notes) = this.Read(
            """{"items":[{"item":"#1","wave":3,"dependsOn":["#2"]},{"item":"#2","wave":9,"dependsOn":["#3"]},{"item":"#3","wave":-4,"dependsOn":["#1","#3"]},{"item":"#4","wave":1}]}""");

        var byId = entries.ToDictionary(e => e.ItemId);
        entries.ShouldAllBe(e => e.DependsOn.All(d => byId[d].Wave <= e.Wave));
        entries.Select(e => e.Wave).Distinct().Order().ShouldBe([1, 2, 3]);
        notes.ShouldContain(n => n.Contains("waited for each other", StringComparison.Ordinal));

        bool Ends(Guid id, int depth) => depth < 10 && byId[id].DependsOn.All(d => Ends(d, depth + 1));
        entries.Count(e => Ends(e.ItemId, 0)).ShouldBe(4);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"items":5}""")]
    [InlineData("""{"items":[{"item":"#77"}]}""")]
    [InlineData("[]")]
    public void Plan_ThatCannotBeRead_IsRefused(string json) =>
        Should.Throw<InvalidOperationException>(() => this.Read(json)).Message.ShouldContain("no readable plan");

    [Fact]
    public void Rules_LetEachStepDoItsPartOnly()
    {
        var item = Guid.NewGuid();
        BacklogActor Step(string type, params Guid[] scope) => new(type, "s", Guid.NewGuid(), scope);

        foreach (var type in StepCatalog.All)
        {
            var may = Enum.GetValues<BacklogAct>().Where(a => BacklogRules.WhyNot(Step(type.Key, item), a, item) is null).ToList();
            may.ShouldBe(type.Key switch
            {
                StepCatalog.Triage or StepCatalog.ApplyPlan => [BacklogAct.Plan],
                StepCatalog.UpdateTicket => [BacklogAct.State, BacklogAct.Comment],
                _ => [],
            });
        }

        BacklogRules.WhyNot(Step(StepCatalog.UpdateTicket, Guid.NewGuid()), BacklogAct.State, item).ShouldBe("the run was not started for this item");
    }

    [Fact]
    public void BacklogWorkflow_KeepsItsSettings_ThroughParserAndWriter()
    {
        const string yaml = """
            kind: Workflow
            id: plan
            trigger: { kind: OnBacklog }
            actions:
              - { kind: InvokeAgent, id: triage, agent: { name: triage, role: triage, harness: stub } }
              - { kind: System, id: apply, run: applyPlan }
              - { kind: System, id: waves, run: startWaves, limit: 5 }
            """;
        var spec = WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse(yaml)))));

        spec.TriggerKind.ShouldBe(WorkflowSpec.OnBacklog);
        spec.Nodes[2].System!.Limit.ShouldBe(5);
        StepCatalog.Unusual(spec).ShouldBeEmpty();
        Should.Throw<Exception>(() => new WorkflowYamlParser().Parse(yaml.Replace("OnBacklog", "OnTaskCreated", StringComparison.Ordinal)));
        Should.Throw<Exception>(() => new WorkflowYamlParser().Parse(yaml.Replace("limit: 5", "limit: 500", StringComparison.Ordinal)));
    }
}
