namespace AgentFlowCode.Domain;

using System.Text.RegularExpressions;

/// <summary>A status of a tracker whose statuses everybody names as they like, in the order of the tracker (ADR 0057).</summary>
public sealed record TrackerStatus(string Id, string Name, bool IsClosed);

public static partial class TrackerStatuses
{
    /// <summary>Open until the status that says somebody works on it, closed by the word of the tracker.</summary>
    public static BacklogItemState StateOf(this IReadOnlyList<TrackerStatus> all, string? id)
    {
        var index = all.ToList().FindIndex(s => s.Id == id);
        return index < 0 ? BacklogItemState.Open
            : all[index].IsClosed ? BacklogItemState.Done
            : all.For(BacklogItemState.InProgress) is { } started && index >= all.ToList().IndexOf(started) ? BacklogItemState.InProgress
            : BacklogItemState.Open;
    }

    /// <summary>The status that fits a state best; null when there is none.</summary>
    public static TrackerStatus? For(this IReadOnlyList<TrackerStatus> all, BacklogItemState state)
    {
        var (open, closed) = (all.Where(s => !s.IsClosed).ToList(), all.Where(s => s.IsClosed).ToList());
        return state switch
        {
            BacklogItemState.Open => open.FirstOrDefault(),
            BacklogItemState.InProgress => open.Find(s => WorkedOn().IsMatch(s.Name)) ?? open.ElementAtOrDefault(1),
            _ => closed.Find(s => Finished().IsMatch(s.Name)) ?? closed.FirstOrDefault(),
        };
    }

    /// <summary>For a tracker that does not say which status ends a ticket.</summary>
    public static bool IsFinished(string name) => Finished().IsMatch(name.Trim());

    [GeneratedRegex("progress|doing|develop|arbeit|cours|curso", RegexOptions.IgnoreCase)]
    private static partial Regex WorkedOn();

    [GeneratedRegex("^(done|closed|fixed|resolved|completed?|erledigt|geschlossen|abgeschlossen|behoben)$", RegexOptions.IgnoreCase)]
    private static partial Regex Finished();
}
