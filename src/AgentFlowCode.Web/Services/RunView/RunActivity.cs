using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Domain;

namespace AgentFlowCode.Web.Services.RunView;

/// <summary>One recorded activity of a node; <see cref="EndedAt"/> is null while it runs.</summary>
public sealed record ActivityEntry(
    string Station, string Label, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, bool Failed = false);

/// <summary>The headline of the activity panel.</summary>
public sealed record ActivityNow(
    string Tone, string Station, string Kind, string Title, string Detail,
    DateTimeOffset? Since, DateTimeOffset? Until, string Caption, bool Bad = false);

/// <summary>A station of the activity map: who or what a call goes to.</summary>
/// <param name="Side">-1 left, 1 right, 0 above the hull.</param>
public sealed record ActivityStation(string Id, string Name, string Tone, int Side, int Row, string Icon);

/// <summary>
/// What a node did, from the recorded run events and questions. Only what the
/// run records is shown: agents do not report tool calls, context or cost yet,
/// so those stations stay unused instead of showing invented numbers.
/// </summary>
public static class RunActivity
{
    public const string You = "you";
    public const string Model = "model";
    public const string AgentFlow = "agentflow";

    // Names, sides and glyphs of AgentFlow's activity/stations.ts, see NOTICE.
    public static IReadOnlyList<ActivityStation> Stations =>
    [
        new(You, L.T("You"), "warn", 0, -1, "M-2.9 -4.6a2.9 2.9 0 1 0 5.8 0a2.9 2.9 0 1 0 -5.8 0M-6.4 7.4v-1.2a4.2 4.2 0 0 1 4.2 -4.2h4.4a4.2 4.2 0 0 1 4.2 4.2v1.2"),
        new(Model, L.T("Model"), "think", -1, 0, "M0 -8C.9 -2.6 2.6 -.9 8 0C2.6 .9 .9 2.6 0 8C-.9 2.6 -2.6 .9 -8 0C-2.6 -.9 -.9 -2.6 0 -8z"),
        new(AgentFlow, "AgentFlow", "accent", -1, 1, "M-8 -3h5v6h-5zM3 -8h5v6h-5zM3 2h5v6h-5zM-3 0h3M0 -5v10M0 -5h3M0 5h3"),
        new("skills", L.T("Skills"), "live", -1, 2, "M0 -4.6c-2.2 -1.7 -4.8 -1.9 -7.6 -1.9v11c2.8 0 5.4 .2 7.6 1.9c2.2 -1.7 4.8 -1.9 7.6 -1.9v-11c-2.8 0 -5.4 .2 -7.6 1.9zM0 -4.6v11"),
        new("agents", L.T("Agents"), "live", -1, 3, "M-8 0h4.5M-3.5 0c3.4 0 3 -5.2 6.6 -5.2M-3.5 0c3.4 0 3 5.2 6.6 5.2M3.4 -5.2a2.2 2.2 0 1 0 4.4 0a2.2 2.2 0 1 0 -4.4 0M3.4 5.2a2.2 2.2 0 1 0 4.4 0a2.2 2.2 0 1 0 -4.4 0"),
        new("files", L.T("Files"), "live", 1, 0, "M-8 -5.5h5.2l2 2.3h8.8v9.2h-16z"),
        new("shell", L.T("Shell"), "live", 1, 1, "M-8 -6.5h16v13h-16zM-4.6 -2.2l3 2.4l-3 2.4M.6 3h4"),
        new("git", "Git", "live", 1, 2, "M-6.6 -5.5a2.1 2.1 0 1 0 4.2 0a2.1 2.1 0 1 0 -4.2 0M-6.6 5.5a2.1 2.1 0 1 0 4.2 0a2.1 2.1 0 1 0 -4.2 0M2.9 -2.5a2.1 2.1 0 1 0 4.2 0a2.1 2.1 0 1 0 -4.2 0M-4.5 -3.4v6.8M5 -.4c0 3.6 -9.5 1.6 -9.5 4.6"),
        new("network", L.T("Network"), "live", 1, 3, "M-7.6 -1.6a10.8 10.8 0 0 1 15.2 0M-4.7 1.9a6.7 6.7 0 0 1 9.4 0M-1.9 5.2a2.7 2.7 0 0 1 3.8 0"),
    ];

    public static ActivityStation StationOf(string id) => Stations.First(s => s.Id == id);

    /// <summary>The node's recorded activities, oldest first.</summary>
    public static IReadOnlyList<ActivityEntry> Entries(RunDto run, string nodeId)
    {
        var node = run.Graph.Nodes.FirstOrDefault(n => n.Id == nodeId);
        var agent = node is null ? nodeId : $"{node.AgentName} ({node.Harness})";
        // Approvals and system steps run without an agent, so no model call is shown.
        var hasAgent = node is null || RunCardMapper.KindOf(node) == RunCardKind.Agent;
        var entries = new List<ActivityEntry>();
        DateTimeOffset? started = null;
        foreach (var evt in run.Events.Where(e => e.NodeId == nodeId).OrderBy(e => e.Timestamp))
        {
            switch (evt.Type)
            {
                case RunEventTypes.NodeStarted:
                    started = evt.Timestamp;
                    entries.Add(new ActivityEntry(AgentFlow, L.T("Start the step"), evt.Timestamp, evt.Timestamp));
                    break;
                case RunEventTypes.NodeCompleted or RunEventTypes.NodeFailed when started is { } since:
                    if (hasAgent)
                    {
                        entries.Add(new ActivityEntry(Model, agent, since, evt.Timestamp, evt.Type == RunEventTypes.NodeFailed));
                    }

                    started = null;
                    break;
            }
        }

        var isOver = run.State is "Completed" or "Failed";
        if (hasAgent && started is { } open)
        {
            entries.Add(new ActivityEntry(Model, agent, open, isOver ? run.CompletedAt ?? open : null, run.State == "Failed"));
        }

        foreach (var question in run.Questions.Where(q => q.NodeId == nodeId))
        {
            entries.Add(question.AutoAnswered
                ? new ActivityEntry(AgentFlow, L.T("Answered by default: {0}", question.Answer), question.AskedAt, question.AnsweredAt ?? question.AskedAt)
                : new ActivityEntry(You, question.Prompt, question.AskedAt, question.AnsweredAt ?? (isOver ? run.CompletedAt : null)));
        }

        return [.. entries.OrderBy(e => e.StartedAt).ThenBy(e => e.Station == AgentFlow ? 0 : 1)];
    }

    /// <summary>What the node is doing right now; waiting for a person outranks everything.</summary>
    public static ActivityNow Now(RunCard card, IReadOnlyList<ActivityEntry> entries)
    {
        var tally = L.T("Step {0} · {1} so far", Math.Max(1, entries.Count(e => e.Station == Model)), Calls(entries.Count));
        var first = entries.Count > 0 ? entries[0].StartedAt : card.StartedAt;
        if (RunCardState.IsWaiting(card.State))
        {
            var asked = entries.LastOrDefault(e => e.Station == You && e.EndedAt is null);
            return new("is-wait", You, L.T("Waiting for you"), asked?.Label ?? L.T("A question for you"),
                L.T("The run cannot go on until you answer."), asked?.StartedAt, null, L.T("waiting"));
        }

        return card.State switch
        {
            RunCardState.Running => new("is-think", Model, L.T("Working"), L.T("{0} is working", card.Title), tally, card.StartedAt, null, L.T("this step")),
            RunCardState.Failed => new("is-idle", AgentFlow, L.T("Failed"), L.T("{0} failed", card.Title), card.Error ?? L.T("No error text was recorded."),
                first, card.EndedAt ?? entries.LastOrDefault()?.EndedAt ?? first, "total", Bad: true),
            RunCardState.Completed => new("is-done", AgentFlow, L.T("Finished"), L.T("{0} is done", card.Title), tally.Replace(L.T(" so far"), string.Empty, StringComparison.Ordinal),
                first, entries.Select(e => e.EndedAt).Append(card.EndedAt).Max(), "total"),
            _ => new("is-idle", Model, L.T("Not started"), L.T("Nothing is running"), L.T("This step starts when the one before it is done."), null, null, string.Empty),
        };
    }

    public static string Calls(int count) => L.N(count, "{0} call", "{0} calls");

    /// <summary>"0:07", "3:05", "1:02:03".</summary>
    public static string Clock(TimeSpan time)
    {
        var t = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    /// <summary>How long a finished activity took: "300 ms", "2.4 s", "01:05".</summary>
    public static string Took(TimeSpan time) => time.TotalMilliseconds switch
    {
        < 1000 => FormattableString.Invariant($"{Math.Max(0, time.TotalMilliseconds):0} ms"),
        < 60_000 => FormattableString.Invariant($"{time.TotalSeconds:0.0} s"),
        _ => Clock(time),
    };
}
