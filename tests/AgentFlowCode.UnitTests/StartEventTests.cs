namespace AgentFlowCode.UnitTests;

using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>Events that start a workflow: the format and the schedule (issue #88, ADR 0065).</summary>
public sealed class StartEventTests
{
    private static string Yaml(string trigger) => $"kind: Workflow\nid: care\ntitle: Care\ntrigger:\n{trigger}\nactions:\n  - kind: InvokeAgent\n    id: look\n    title: Look\n    agent:\n      name: a\n      role: analyst\n      harness: claude\n";

    [Fact]
    public void Events_KeepTheirFilters_ThroughFormAndYaml()
    {
        var model = new WorkflowYamlParser().Parse(Yaml("  kind: OnTaskCreated\n  events:\n    - on: release.failed\n      stage: Production\n    - on: schedule\n      cron: 0 6 * * 1-5\n      zone: Europe/Berlin"));

        var again = new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(WorkflowYamlWriter.ToSpec(model))).Trigger.Events;

        again.ShouldBe(model.Trigger.Events);
        again.Select(e => (e.Title, e.Only)).ShouldBe([("Release failed", "Production"), ("At a time", "0 6 * * 1-5 \u00b7 Europe/Berlin")]);
        WorkflowYamlWriter.Write(WorkflowYamlWriter.ToSpec(new WorkflowYamlParser().Parse(Yaml("  kind: OnTaskCreated")))).ShouldNotContain("events");
    }

    [Theory]
    [InlineData("- on: full-moon", "no event")]
    [InlineData("- on: schedule", "needs 'cron'")]
    [InlineData("- on: schedule\n      cron: 99 * * * *", "needs 'cron'")]
    [InlineData("- on: schedule\n      cron: 0 6 * * *\n      zone: Mars/Base", "not known")]
    [InlineData("- on: run.failed\n      stage: live", "has no 'stage'")]
    public void AWrongEvent_IsRefused_WithTheReason(string e, string reason) =>
        string.Join(' ', Should.Throw<WorkflowParseException>(() => new WorkflowYamlParser().Parse(Yaml("  kind: OnTaskCreated\n  events:\n    " + e))).Errors).ShouldContain(reason);

    [Fact]
    public void ASchedule_MakesUpOnce_WhatItMissed()
    {
        var daily = new StartEvent { On = EventKinds.Schedule, Cron = "0 6 * * *", Zone = "Europe/Berlin" };
        static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        EventKinds.LastDue(daily, At("2027-01-01T05:30Z"), At("2027-01-01T20:00Z")).ShouldBeNull();
        EventKinds.LastDue(daily, At("2027-01-01T04:30Z"), At("2027-01-01T05:00Z")).ShouldBe(At("2027-01-01T05:00Z"));
        EventKinds.LastDue(daily, At("2026-12-01T00:00Z"), At("2027-01-04T12:00Z")).ShouldBe(At("2027-01-04T05:00Z"));
        EventKinds.LastDue(daily, At("2027-07-01T00:00Z"), At("2027-07-01T12:00Z")).ShouldBe(At("2027-07-01T04:00Z"), "summer time");
    }
}
