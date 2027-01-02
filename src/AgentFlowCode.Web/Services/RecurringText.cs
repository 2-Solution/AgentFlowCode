namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Processes;
using AgentFlowCode.Application.WorkflowModeling;

/// <summary>Recurring work in words.</summary>
public static class RecurringText
{
    public static string Trigger(string on) => on switch
    {
        EventKinds.Schedule => "At a time",
        RecurringDesk.CycleStarted => "When a cycle starts",
        RecurringDesk.CycleEnded => "On the last day of a cycle",
        _ => EventKinds.Find(on)?.Title ?? on,
    };

    public static string When(RecurringDto work) => work.On == EventKinds.Schedule
        ? work.Next is { } next ? $"Next on {TimeZoneInfo.ConvertTime(next, EventKinds.ZoneOf(new StartEvent { Zone = work.Zone }) ?? TimeZoneInfo.Utc):ddd yyyy-MM-dd HH:mm} {work.Zone ?? "UTC"}" : $"Schedule {work.Cron}"
        : Trigger(work.On);

    /// <summary>A step type, or null when it cannot be read.</summary>
    public static StepDefinition? Of(string? yaml)
    {
        try
        {
            return yaml is null ? null : StepDefinition.Parse(yaml);
        }
        catch (WorkflowParseException)
        {
            return null;
        }
    }
}
