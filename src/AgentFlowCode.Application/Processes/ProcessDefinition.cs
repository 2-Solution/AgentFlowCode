namespace AgentFlowCode.Application.Processes;

using System.Globalization;
using System.Text.RegularExpressions;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

public enum ProcessWorker
{
    /// <summary>Tickets only wait here.</summary>
    Nobody,
    Person,
    Workflow,
}

/// <summary>A state a ticket can be in.</summary>
/// <param name="Is">What the trackers call it.</param>
/// <param name="Limit">How many tickets may be in it at once.</param>
/// <param name="Workflows">Names of workflows per ticket type, "*" for the others; empty takes the usual one of the ticket.</param>
/// <param name="Then">Where a ticket goes when the workflow is done.</param>
/// <param name="Otherwise">Where it goes when the workflow failed; without it, it stays.</param>
public sealed record ProcessState(
    string Id, string Title, BacklogItemState Is, int? Limit, ProcessWorker By, IReadOnlyDictionary<string, string> Workflows, string? Then, string? Otherwise)
{
    public string? WorkflowFor(string itemType) =>
        this.Workflows.FirstOrDefault(w => w.Key.Equals(itemType, StringComparison.OrdinalIgnoreCase)).Value ?? this.Workflows.GetValueOrDefault("*");
}

/// <param name="Rules">What must be true; each a key of the catalogue, with a value behind a colon where it takes one.</param>
/// <param name="IsAutomatic">Happens as soon as the rules are true.</param>
public sealed record ProcessMove(string From, string To, IReadOnlyList<string> Rules, bool IsAutomatic);

/// <summary>Work in cycles, such as sprints.</summary>
public sealed record ProcessRhythm(int Days, DateOnly Starts)
{
    /// <summary>Counted from 1; 0 before the first one.</summary>
    public int CycleOf(DateOnly day) => day < this.Starts ? 0 : ((day.DayNumber - this.Starts.DayNumber) / this.Days) + 1;

    public (DateOnly First, DateOnly Last) Cycle(int number) =>
        (this.Starts.AddDays((number - 1) * this.Days), this.Starts.AddDays((number * this.Days) - 1));
}

/// <summary>The way of a ticket from the wish to the end (ADR 0068). The YAML file is the process.</summary>
public sealed partial record ProcessDefinition
{
    public const int MaxStates = 20;

    public string Id { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public IReadOnlyList<ProcessState> States { get; init; } = [];

    public IReadOnlyList<ProcessMove> Moves { get; init; } = [];

    public ProcessRhythm? Rhythm { get; init; }

    private static readonly IDeserializer Reader = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    private static readonly ISerializer Writer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults | DefaultValuesHandling.OmitEmptyCollections).Build();

    public ProcessState? Find(string? id) => this.States.FirstOrDefault(s => s.Id == id);

    /// <summary>Where a ticket belongs of which only the state of the tracker is known.</summary>
    public ProcessState FirstFor(BacklogItemState state) =>
        this.States.FirstOrDefault(s => s.Is == state)
        ?? (state is BacklogItemState.Done or BacklogItemState.Closed ? this.States.FirstOrDefault(s => s.Is is BacklogItemState.Done or BacklogItemState.Closed) : null)
        ?? this.States[0];

    public IEnumerable<ProcessMove> From(string state) => this.Moves.Where(m => m.From == state);

    /// <summary>The ways a person can take: also those of the workflow, for when it does not get there.</summary>
    public IEnumerable<ProcessMove> Ways(string state) =>
        this.From(state).Concat(new[] { this.Find(state)?.Then, this.Find(state)?.Otherwise }.OfType<string>().Where(t => !this.Moves.Any(m => m.From == state && m.To == t))
            .Select(t => new ProcessMove(state, t, [], false)));

    /// <param name="whyNoRule">Says what is wrong with a rule, or null.</param>
    /// <exception cref="WorkflowParseException">Everything that is wrong with it.</exception>
    public static ProcessDefinition Parse(string yaml, Func<string, string?>? whyNoRule = null)
    {
        Dto dto;
        try
        {
            dto = Reader.Deserialize<Dto>(yaml ?? string.Empty) ?? throw new WorkflowParseException(["The file is empty."]);
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new WorkflowParseException([$"The YAML cannot be read (line {e.Start.Line}): {e.InnerException?.Message ?? e.Message}"]);
        }

        var errors = new List<string>();
        if (dto.Kind != "Process")
        {
            errors.Add("kind must be 'Process'.");
        }

        var states = (dto.States ?? []).Select(s => new ProcessState(
            s.Id?.Trim() ?? string.Empty, Text(s.Title) ?? s.Id?.Trim() ?? string.Empty,
            One<BacklogItemState>(s.Is, "is", s.Id, BacklogItemState.Open, errors), s.Limit, One<ProcessWorker>(s.By, "by", s.Id, ProcessWorker.Nobody, errors),
            s.Workflows ?? [], Text(s.Then), Text(s.Otherwise))).ToList();
        ProcessRhythm? rhythm = null;
        if (dto.Rhythm is { } r)
        {
            if (r.Days is < 1 or > 366 || !DateOnly.TryParseExact(r.Starts, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var starts))
            {
                errors.Add("rhythm needs days (1 to 366) and starts (such as 2027-01-04).");
            }
            else
            {
                rhythm = new ProcessRhythm(r.Days, starts);
            }
        }

        var process = new ProcessDefinition
        {
            Id = dto.Id?.Trim() ?? string.Empty, Title = Text(dto.Title) ?? dto.Id?.Trim() ?? string.Empty, Description = Text(dto.Description) ?? string.Empty,
            States = states, Rhythm = rhythm,
            Moves = [.. (dto.Moves ?? []).Select(m => new ProcessMove(m.From?.Trim() ?? string.Empty, m.To?.Trim() ?? string.Empty, [.. (m.Rules ?? []).Select(x => x?.Trim() ?? string.Empty)], m.Auto))],
        };
        errors.AddRange(process.Problems(whyNoRule));
        return errors.Count == 0 ? process : throw new WorkflowParseException(errors);
    }

    public string ToYaml() => Writer.Serialize(new Dto
    {
        Kind = "Process", Id = this.Id, Title = this.Title, Description = this.Description.Length == 0 ? null : this.Description,
        States = [.. this.States.Select(s => new StateDto
        {
            Id = s.Id, Title = s.Title, Is = Name(s.Is), Limit = s.Limit, By = s.By == ProcessWorker.Nobody ? null : Name(s.By),
            Workflows = s.Workflows.Count == 0 ? null : new(s.Workflows), Then = s.Then, Otherwise = s.Otherwise,
        })],
        Moves = [.. this.Moves.Select(m => new MoveDto { From = m.From, To = m.To, Rules = [.. m.Rules], Auto = m.IsAutomatic })],
        Rhythm = this.Rhythm is { } r ? new RhythmDto { Days = r.Days, Starts = r.Starts.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } : null,
    });

    private IEnumerable<string> Problems(Func<string, string?>? whyNoRule)
    {
        if (!IdPattern().IsMatch(this.Id))
        {
            yield return "'id' is needed: small letters, digits and -, at most 60.";
        }

        if (this.States.Count is < 2 or > MaxStates)
        {
            yield return $"A process has 2 to {MaxStates} states.";
            yield break;
        }

        var ids = this.States.Select(s => s.Id).ToHashSet();
        if (ids.Count != this.States.Count)
        {
            yield return "Two states have the same id.";
        }

        if (!this.States.Any(s => s.Is is BacklogItemState.Done or BacklogItemState.Closed))
        {
            yield return "One state must be the end: is: done or is: closed.";
        }

        foreach (var state in this.States)
        {
            var name = $"State '{state.Id}'";
            if (!IdPattern().IsMatch(state.Id))
            {
                yield return $"{name}: an id has small letters, digits and -, at most 60.";
            }

            if (state.Limit is < 1)
            {
                yield return $"{name}: the limit is at least 1.";
            }

            if (state.By == ProcessWorker.Workflow && state.Then is null)
            {
                yield return $"{name}: 'then' says where a ticket goes when the workflow is done.";
            }

            if (state.By != ProcessWorker.Workflow && (state.Then ?? state.Otherwise) is not null | state.Workflows.Count > 0)
            {
                yield return $"{name}: 'then', 'otherwise' and 'workflows' need by: workflow.";
            }

            if (state.By == ProcessWorker.Workflow && state.Is is BacklogItemState.Done or BacklogItemState.Closed)
            {
                yield return $"{name}: nobody works at the end.";
            }

            foreach (var target in new[] { state.Then, state.Otherwise }.OfType<string>().Where(t => !ids.Contains(t) || t == state.Id))
            {
                yield return $"{name}: '{target}' is no other state.";
            }
        }

        foreach (var move in this.Moves)
        {
            var name = $"Move from '{move.From}' to '{move.To}'";
            if (!ids.Contains(move.From) || !ids.Contains(move.To) || move.From == move.To)
            {
                yield return $"{name}: both must be states, and different ones.";
            }

            if (move is { IsAutomatic: true, Rules.Count: 0 } || (move.IsAutomatic && move.Rules.Contains("approved")))
            {
                yield return $"{name}: an automatic move needs a rule that no person has to fulfil.";
            }

            foreach (var problem in move.Rules.Select(r => whyNoRule?.Invoke(r)).OfType<string>())
            {
                yield return $"{name}: {problem}";
            }

            if (move.Rules.Contains("in-cycle") && this.Rhythm is null)
            {
                yield return $"{name}: 'in-cycle' needs a rhythm.";
            }
        }

        if (this.Moves.GroupBy(m => (m.From, m.To)).Any(g => g.Count() > 1))
        {
            yield return "A move is there twice.";
        }

        // Back and forth by itself would never end.
        foreach (var start in this.States)
        {
            var (at, seen) = (start.Id, new HashSet<string>());
            while (this.Moves.FirstOrDefault(m => m.IsAutomatic && m.From == at)?.To is { } next && seen.Add(at))
            {
                at = next;
            }

            if (seen.Contains(at) && at == start.Id)
            {
                yield return $"The automatic moves lead from '{start.Id}' back to itself.";
                break;
            }
        }
    }

    private static T One<T>(string? text, string field, string? state, T usual, List<string> errors)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return usual;
        }

        if (Enum.TryParse<T>(text.Trim(), true, out var value) && Enum.IsDefined(value) && !char.IsAsciiDigit(text.Trim()[0]))
        {
            return value;
        }

        errors.Add($"State '{state}': '{field}' is one of: {string.Join(", ", Enum.GetValues<T>().Select(Name))}.");
        return usual;
    }

    private static string Name<T>(T value)
        where T : struct, Enum => char.ToLowerInvariant(value.ToString()[0]) + value.ToString()[1..];

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,59}$")]
    private static partial Regex IdPattern();

    private sealed class Dto
    {
        public string? Kind { get; set; }

        public string? Id { get; set; }

        public string? Title { get; set; }

        public string? Description { get; set; }

        public List<StateDto>? States { get; set; }

        public List<MoveDto>? Moves { get; set; }

        public RhythmDto? Rhythm { get; set; }
    }

    private sealed class StateDto
    {
        public string? Id { get; set; }

        public string? Title { get; set; }

        [YamlMember(DefaultValuesHandling = DefaultValuesHandling.Preserve)]
        public string? Is { get; set; }

        public int? Limit { get; set; }

        public string? By { get; set; }

        public Dictionary<string, string>? Workflows { get; set; }

        public string? Then { get; set; }

        public string? Otherwise { get; set; }
    }

    private sealed class MoveDto
    {
        public string? From { get; set; }

        public string? To { get; set; }

        public List<string>? Rules { get; set; }

        public bool Auto { get; set; }
    }

    private sealed class RhythmDto
    {
        public int Days { get; set; }

        public string? Starts { get; set; }
    }
}
