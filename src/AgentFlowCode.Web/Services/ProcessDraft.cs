namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Application.Processes;
using AgentFlowCode.Domain;

/// <summary>A process while it is edited as a form.</summary>
public sealed class ProcessDraft
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public List<State> States { get; } = [];

    public List<Move> Moves { get; } = [];

    public bool HasRhythm { get; set; }

    public int Days { get; set; } = 14;

    public DateOnly Starts { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);

    public sealed class State
    {
        public string Id { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public BacklogItemState Is { get; set; } = BacklogItemState.InProgress;

        public int? Limit { get; set; }

        public ProcessWorker By { get; set; }

        /// <summary>One workflow by name for all tickets; empty takes the usual one. Others per type stay as the file has them.</summary>
        public string Workflow { get; set; } = string.Empty;

        public IReadOnlyDictionary<string, string> PerType { get; set; } = new Dictionary<string, string>();

        public string Then { get; set; } = string.Empty;

        public string Otherwise { get; set; } = string.Empty;
    }

    public sealed class Move
    {
        public string From { get; set; } = string.Empty;

        public string To { get; set; } = string.Empty;

        /// <summary>Each rule with what stands behind its colon.</summary>
        public Dictionary<string, string> Rules { get; } = [];

        public bool IsAutomatic { get; set; }
    }

    public static ProcessDraft Of(ProcessDefinition p)
    {
        var draft = new ProcessDraft { Id = p.Id, Title = p.Title, Description = p.Description, HasRhythm = p.Rhythm is not null };
        if (p.Rhythm is { } rhythm)
        {
            (draft.Days, draft.Starts) = (rhythm.Days, rhythm.Starts);
        }

        draft.States.AddRange(p.States.Select(s => new State
        {
            Id = s.Id, Title = s.Title, Is = s.Is, Limit = s.Limit, By = s.By, Workflow = s.Workflows.GetValueOrDefault("*", string.Empty),
            PerType = s.Workflows.Where(w => w.Key != "*").ToDictionary(), Then = s.Then ?? string.Empty, Otherwise = s.Otherwise ?? string.Empty,
        }));
        foreach (var m in p.Moves)
        {
            var move = new Move { From = m.From, To = m.To, IsAutomatic = m.IsAutomatic };
            foreach (var parts in m.Rules.Select(r => r.Split(':', 2)))
            {
                move.Rules[parts[0]] = parts.Length > 1 ? parts[1] : string.Empty;
            }

            draft.Moves.Add(move);
        }

        return draft;
    }

    /// <summary>Not checked; reading it again says what is wrong.</summary>
    public ProcessDefinition ToDefinition() => new()
    {
        Id = this.Id, Title = this.Title.Trim(), Description = this.Description.Trim(), Rhythm = this.HasRhythm ? new(this.Days, this.Starts) : null,
        States = [.. this.States.Select(s => new ProcessState(
            s.Id, s.Title.Trim(), s.Is, s.Limit, s.By,
            s.By != ProcessWorker.Workflow ? new Dictionary<string, string>() : s.PerType.Concat(s.Workflow.Length == 0 ? [] : [KeyValuePair.Create("*", s.Workflow)]).ToDictionary(),
            s.By == ProcessWorker.Workflow && s.Then.Length > 0 ? s.Then : null, s.By == ProcessWorker.Workflow && s.Otherwise.Length > 0 ? s.Otherwise : null))],
        Moves = [.. this.Moves.Select(m => new ProcessMove(m.From, m.To, [.. m.Rules.Select(r => r.Value.Length > 0 ? $"{r.Key}:{r.Value}" : r.Key)], m.IsAutomatic))],
    };

    public void AddState()
    {
        var number = this.States.Count + 1;
        while (this.States.Exists(s => s.Id == $"state-{number}"))
        {
            number++;
        }

        this.States.Insert(Math.Max(0, this.States.Count - 1), new State { Id = $"state-{number}", Title = L.T("New state") }); // The end stays at the end.
    }

    public void Remove(State state)
    {
        this.States.Remove(state);
        this.Moves.RemoveAll(m => m.From == state.Id || m.To == state.Id);
        foreach (var other in this.States)
        {
            (other.Then, other.Otherwise) = (other.Then == state.Id ? string.Empty : other.Then, other.Otherwise == state.Id ? string.Empty : other.Otherwise);
        }
    }

    public void Shift(State state, int by)
    {
        var at = this.States.IndexOf(state);
        if (at + by >= 0 && at + by < this.States.Count)
        {
            this.States.RemoveAt(at);
            this.States.Insert(at + by, state);
        }
    }
}
