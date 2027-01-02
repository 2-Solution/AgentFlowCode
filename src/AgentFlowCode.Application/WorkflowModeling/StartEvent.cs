namespace AgentFlowCode.Application.WorkflowModeling;

using Cronos;

/// <summary>An event that starts a workflow (ADR 0065); the filters are empty when they do not matter.</summary>
public sealed record StartEvent
{
    /// <summary>One of <see cref="EventKinds.All"/>.</summary>
    public string On { get; set; } = EventKinds.Schedule;

    /// <summary>Only tickets of this type.</summary>
    public string? Type { get; set; }

    /// <summary>Only this stage, by name.</summary>
    public string? Stage { get; set; }

    /// <summary>Only this repository, by name.</summary>
    public string? Repository { get; set; }

    /// <summary>When, for a schedule: minute, hour, day, month, weekday.</summary>
    public string? Cron { get; set; }

    /// <summary>Time zone of the schedule, such as Europe/Berlin; UTC without it.</summary>
    public string? Zone { get; set; }

    /// <summary>What it is called in the chart.</summary>
    public string Title => EventKinds.Find(this.On)?.Title ?? this.On;

    /// <summary>The filters, short.</summary>
    public string Only => string.Join(" \u00b7 ", new[] { this.Type, this.Stage, this.Repository, this.Cron, this.Zone }.Where(t => !string.IsNullOrWhiteSpace(t)));
}

/// <param name="Filter">What narrows it down: "type", "stage", "repository" or "cron".</param>
public sealed record EventKind(string Key, string Title, string Filter);

/// <summary>The events there are. In messages they are called "agentflowcode." and the key, as CloudEvents asks.</summary>
public static class EventKinds
{
    public const string TicketCreated = "ticket.created";
    public const string TicketChanged = "ticket.changed";
    public const string Schedule = "schedule";
    public const string ReleaseSucceeded = "release.succeeded";
    public const string ReleaseFailed = "release.failed";
    public const string StageUnreachable = "stage.unreachable";
    public const string RunFailed = "run.failed";
    public const string PullRequestOpened = "pull-request.opened";
    public const string PullRequestChanged = "pull-request.changed";
    public const string CommitsPushed = "commits.pushed";

    public static IReadOnlyList<EventKind> All { get; } =
    [
        new(Schedule, "At a time", "cron"),
        new(TicketCreated, "New ticket", "type"),
        new(TicketChanged, "Ticket changed", "type"),
        new(CommitsPushed, "New commits", "repository"),
        new(PullRequestOpened, "Pull request opened", "repository"),
        new(PullRequestChanged, "Pull request changed", "repository"),
        new(ReleaseSucceeded, "Release succeeded", "stage"),
        new(ReleaseFailed, "Release failed", "stage"),
        new(StageUnreachable, "Stage does not answer", "stage"),
        new(RunFailed, "Run failed", string.Empty),
    ];

    public static EventKind? Find(string? key) => All.FirstOrDefault(k => k.Key == key);

    /// <summary>What is wrong with an event, or null.</summary>
    public static string? WhyNot(StartEvent e)
    {
        if (Find(e.On) is not { } kind)
        {
            return $"'{e.On}' is no event; there are: {string.Join(", ", All.Select(k => k.Key))}.";
        }

        foreach (var (name, value) in new[] { ("type", e.Type), ("stage", e.Stage), ("repository", e.Repository), ("cron", e.Cron), ("zone", e.Zone) })
        {
            if (!string.IsNullOrWhiteSpace(value) && name != kind.Filter && !(name == "zone" && kind.Filter == "cron"))
            {
                return $"{e.On} has no '{name}'.";
            }
        }

        return e.On != Schedule ? null
            : !CronExpression.TryParse(e.Cron ?? string.Empty, out _) ? "a schedule needs 'cron' with minute, hour, day, month and weekday, such as 0 6 * * 1-5."
            : ZoneOf(e) is null ? $"the time zone '{e.Zone}' is not known." : null;
    }

    public static TimeZoneInfo? ZoneOf(StartEvent e) =>
        string.IsNullOrWhiteSpace(e.Zone) ? TimeZoneInfo.Utc : TimeZoneInfo.TryFindSystemTimeZoneById(e.Zone.Trim(), out var zone) ? zone : null;

    /// <summary>The last time a schedule was due after one moment and up to another; null when it was not.</summary>
    public static DateTimeOffset? LastDue(StartEvent e, DateTimeOffset after, DateTimeOffset now)
    {
        // Who was off for long makes up once, and need not count every minute since.
        after = after < now.AddDays(-400) ? now.AddDays(-400) : after;
        DateTimeOffset? last = null;
        for (var next = CronExpression.Parse(e.Cron).GetNextOccurrence(after, ZoneOf(e)!); next <= now; next = CronExpression.Parse(e.Cron).GetNextOccurrence(next.Value, ZoneOf(e)!))
        {
            last = next;
        }

        return last;
    }
}
