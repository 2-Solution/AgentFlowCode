namespace AgentFlowCode.Application.Backlogs;

using AgentFlowCode.Domain;

/// <summary>A ticket as its tracker has it now, with its full text (ADR 0067). Never stored.</summary>
/// <param name="Status">The name the tracker gives its state.</param>
public sealed record Ticket(string Key, string Title, string Type, string? Status, string? Text, IReadOnlyList<string> Labels, IReadOnlyList<TicketLink> Links);

/// <param name="Kind">One of <see cref="TicketLinkKind"/>, or the word of the tracker.</param>
public sealed record TicketLink(string Kind, string Key, string? Title = null, string? Status = null);

public sealed record TicketComment(string By, DateTimeOffset? At, string Text);

public static class TicketLinkKind
{
    public const string Parent = "parent";
    public const string Child = "child";
    public const string Blocks = "blocks";
    public const string BlockedBy = "blocked by";
    public const string Duplicates = "duplicates";
    public const string Related = "related";

    /// <summary>Only named in the text, where the tracker has no links or nobody used them.</summary>
    public const string Named = "named in the text";
}

/// <summary>What a tracker can do over its interface. What it cannot is not offered (ADR 0067).</summary>
public enum TrackerAbility
{
    ReadTicket,
    ReadComments,
    WriteComment,

    /// <summary>Links that say what they mean, such as "blocks".</summary>
    LinkKinds,
    Parents,
    Labels,
    Order,

    /// <summary>A state between open and done.</summary>
    InProgress,
}

public static class TrackerAbilities
{
    private static readonly TrackerAbility[] Everything = Enum.GetValues<TrackerAbility>();

    public static bool Can(this BacklogSourceType type, TrackerAbility ability) => type switch
    {
        BacklogSourceType.GitHub => ability is not (TrackerAbility.Order or TrackerAbility.InProgress),
        BacklogSourceType.GitLab => ability is not (TrackerAbility.Parents or TrackerAbility.InProgress),
        BacklogSourceType.Gitea => ability is not (TrackerAbility.Parents or TrackerAbility.Order or TrackerAbility.InProgress),
        BacklogSourceType.YouTrack => ability is not TrackerAbility.Order,
        BacklogSourceType.OpenProject or BacklogSourceType.Redmine => ability is not (TrackerAbility.Labels or TrackerAbility.Order),
        BacklogSourceType.ServiceNow => ability is not (TrackerAbility.Labels or TrackerAbility.Order or TrackerAbility.LinkKinds),
        BacklogSourceType.Webhook => ability is TrackerAbility.ReadTicket or TrackerAbility.WriteComment or TrackerAbility.Parents or TrackerAbility.Labels or TrackerAbility.Order or TrackerAbility.InProgress,
        BacklogSourceType.Local => ability is not (TrackerAbility.ReadComments or TrackerAbility.WriteComment or TrackerAbility.LinkKinds),
        _ => true,
    };

    /// <summary>What is done instead, or null when the thing is just not there.</summary>
    public static string? InsteadOf(this BacklogSourceType type, TrackerAbility ability) => type.Can(ability) ? null : ability switch
    {
        TrackerAbility.InProgress => $"the label '{BacklogItemStateMapping.InProgressLabel}' says that work has begun",
        TrackerAbility.Order => "the order is kept here only",
        TrackerAbility.Labels => "wave and worker are kept here only",
        TrackerAbility.LinkKinds => "tickets named in the text count as linked",
        TrackerAbility.Parents => "what a ticket is part of is kept here only",
        _ => null,
    };

    public static IEnumerable<TrackerAbility> Missing(this BacklogSourceType type) => Everything.Where(a => !type.Can(a));
}
