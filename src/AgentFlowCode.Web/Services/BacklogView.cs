namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Processes;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

/// <summary>An item as a line of the list.</summary>
/// <param name="Parts">How many items are directly below it.</param>
public sealed record BacklogRow(BacklogItemDto Item, int Depth, int Parts, int PartsDone, bool IsFolded);

/// <summary>A backlog as a list with parts below the whole, and as a board (issue #74).</summary>
/// <param name="State">"open", "all" or a column of the board.</param>
public sealed record BacklogView(string? Search = null, string State = BacklogView.Open)
{
    public const string Open = "open";

    public static IReadOnlyList<(string Key, string Text)> Lanes => [("Open", L.T("To do")), ("InProgress", L.T("In progress")), ("Done", L.T("Done"))];

    /// <summary>
    /// The column of an item. One that was started is in progress until somebody, or a step of
    /// its workflow, says that it is done; no run has to change the state of the ticket for that.
    /// </summary>
    public static string LaneOf(BacklogItemDto item) => item.State switch
    {
        "Done" or "Closed" => "Done",
        "InProgress" => "InProgress",
        _ => item.Run is null ? "Open" : "InProgress",
    };

    /// <summary>The process of a backlog, or null when there is none that can be read.</summary>
    public static ProcessDefinition? Read(ProcessDto? process)
    {
        try
        {
            return process is null ? null : ProcessDefinition.Parse(process.Yaml);
        }
        catch (WorkflowParseException)
        {
            return null;
        }
    }

    /// <summary>The state of an item in its process.</summary>
    public static ProcessState PhaseOf(ProcessDefinition process, BacklogItemDto item) =>
        process.Find(item.Phase) ?? process.FirstFor(Enum.TryParse<BacklogItemState>(item.State, out var state) ? state : BacklogItemState.Open);

    public static string KeyOf(BacklogItemDto item) => item.ExternalId ?? "L-" + item.Id.ToString("N")[..8];

    public bool Matches(BacklogItemDto item) =>
        this.State switch { "all" => true, Open => LaneOf(item) != "Done", var lane => LaneOf(item) == lane }
        && (string.IsNullOrWhiteSpace(this.Search) || new[] { KeyOf(item), item.Title, item.ItemTypeName, item.AssignedTo }.Concat(item.Labels ?? [])
            .Any(text => text?.Contains(this.Search.Trim(), StringComparison.CurrentCultureIgnoreCase) == true));

    /// <summary>The lines in their order. What a match is a part of is shown as well, so its place stays clear.</summary>
    /// <param name="folded">Items whose parts are hidden; a search shows them all the same.</param>
    public IReadOnlyList<BacklogRow> Rows(IReadOnlyList<BacklogItemDto> items, IReadOnlySet<Guid> folded)
    {
        var all = items.ToDictionary(i => i.Id);
        var shown = new HashSet<Guid>();
        foreach (var item in items.Where(this.Matches))
        {
            for (var at = item; at is not null && shown.Add(at.Id); at = at.ParentId is { } p ? all.GetValueOrDefault(p) : null)
            {
            }
        }

        var parts = items.Where(i => i.ParentId is { } p && all.ContainsKey(p)).ToLookup(i => i.ParentId!.Value);
        var rows = new List<BacklogRow>();
        var seen = new HashSet<Guid>();
        void Add(BacklogItemDto item, int depth)
        {
            if (!shown.Contains(item.Id) || !seen.Add(item.Id))
            {
                return;
            }

            var below = parts[item.Id].ToList();
            var isFolded = folded.Contains(item.Id) && string.IsNullOrWhiteSpace(this.Search);
            rows.Add(new BacklogRow(item, depth, below.Count, below.Count(i => LaneOf(i) == "Done"), isFolded));
            if (isFolded)
            {
                seen.UnionWith(Below(item.Id));
                return;
            }

            foreach (var part in below)
            {
                Add(part, depth + 1);
            }
        }

        IEnumerable<Guid> Below(Guid id)
        {
            var found = new HashSet<Guid>();
            var open = new Stack<Guid>([id]);
            while (open.TryPop(out var next))
            {
                foreach (var part in parts[next].Where(i => found.Add(i.Id)))
                {
                    open.Push(part.Id);
                }
            }

            return found;
        }

        foreach (var item in items.Where(i => i.ParentId is not { } p || !all.ContainsKey(p)))
        {
            Add(item, 0);
        }

        foreach (var item in items) // Items a tracker put in a circle are not lost.
        {
            Add(item, 0);
        }

        return rows;
    }
}
