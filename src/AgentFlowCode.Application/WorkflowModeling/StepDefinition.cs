namespace AgentFlowCode.Application.WorkflowModeling;

using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>What a form field or a result can hold.</summary>
public static class StepValue
{
    public const string Text = "text";
    public const string Number = "number";
    public const string YesNo = "yesNo";
    public const string Choice = "choice";

    public static readonly IReadOnlyList<string> Inputs = [Text, Number, YesNo, Choice];
    public static readonly IReadOnlyList<string> Results = [Text, Number, YesNo];

    /// <summary>Whether two values are the same: yes is true, and 1.0 is 1.</summary>
    public static bool Same(string? a, string? b) =>
        a is not null && b is not null && (Read(YesNo, a) is { } yes ? yes == Read(YesNo, b)
            : double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ? x.Equals(y)
            : string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The value as it is kept, or null when it is none of this type.</summary>
    public static string? Read(string type, string? value, IReadOnlyList<string>? choices = null) => value?.Trim() is not { } text ? null : type switch
    {
        Number => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? text : null,
        YesNo => text.ToLowerInvariant() switch { "true" or "yes" => "true", "false" or "no" => "false", _ => null },
        Choice => choices?.FirstOrDefault(c => c.Equals(text, StringComparison.OrdinalIgnoreCase)),
        _ => text,
    };
}

/// <summary>A form field of a step; the script gets it as INPUT_NAME.</summary>
public sealed record StepInput(string Name, string Type, string Label, string? Default, bool IsRequired, IReadOnlyList<string> Choices)
{
    public string? WhyNot(string? value) =>
        string.IsNullOrWhiteSpace(value) ? this.IsRequired && string.IsNullOrWhiteSpace(this.Default) ? $"'{this.Name}' is missing." : null
        : StepReference.IsIn(value) || StepValue.Read(this.Type, value, this.Choices) is not null ? null
        : $"'{this.Name}' takes {(this.Type == StepValue.Choice ? "one of: " + string.Join(", ", this.Choices) : this.Type == StepValue.YesNo ? "yes or no" : "a " + this.Type)}, not '{value}'.";
}

/// <summary>What a step finds out; later steps and decisions can use it.</summary>
public sealed record StepResult(string Name, string Type);

/// <summary>A result of an earlier step inside a value: ${step.name}.</summary>
public static partial class StepReference
{
    public static bool IsIn(string value) => Pattern.IsMatch(value);

    /// <summary>The names of the results a value refers to.</summary>
    public static IEnumerable<string> In(string value) => Pattern.Matches(value).Select(m => m.Groups[1].Value);

    /// <summary>The value with the results put in.</summary>
    public static string Fill(string value, IReadOnlyDictionary<string, string> results) => Pattern.Replace(value, m => results.TryGetValue(m.Groups[1].Value, out var found)
        ? found : throw new InvalidOperationException($"no step before has the result '{m.Groups[1].Value}'."));

    [GeneratedRegex(@"\$\{([A-Za-z0-9_-]+\.[a-z][a-z0-9_]*)\}")]
    private static partial Regex Pattern { get; }
}

/// <summary>
/// A step type somebody made (ADR 0066). The YAML file is the type: it is what is
/// stored, compared, exported and imported.
/// </summary>
public sealed partial record StepDefinition
{
    public const int MaxScript = 60_000;
    public const string Group = "Own";

    /// <summary>Keys a step type may name; so none can ask for a key of the server.</summary>
    public const string KeyPrefix = "STEP_";

    public string Id { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    /// <summary>A name of the set, or the data of the paths of an SVG (18 by 18).</summary>
    public string Icon { get; init; } = string.Empty;

    public IReadOnlyList<StepInput> Inputs { get; init; } = [];

    public IReadOnlyList<StepResult> Results { get; init; } = [];

    /// <summary>What the system runs; with a first line #! in that language, else in sh.</summary>
    public string? Script { get; init; }

    /// <summary>What a model is asked about the output of the script; its answer gives the results.</summary>
    public string? Ask { get; init; }

    /// <summary>Runs after the answer, with the results.</summary>
    public string? After { get; init; }

    /// <summary>What an agent does, in place of a script.</summary>
    public string? Duties { get; init; }

    /// <summary>The system commits what the step changed. Without it the step should change nothing.</summary>
    public bool ChangesFiles { get; init; }

    public int TimeoutMinutes { get; init; } = 10;

    /// <summary>NAMES of variables of the runner, all with <see cref="KeyPrefix"/>.</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>Labels of the runner it always needs.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    public bool IsAgent => this.Duties is not null;

    public bool AsksModel => this.Ask is not null;

    private static readonly IDeserializer Reader = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    private static readonly ISerializer Writer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults | DefaultValuesHandling.OmitEmptyCollections).Build();

    /// <exception cref="WorkflowParseException">Everything that is wrong with it.</exception>
    public static StepDefinition Parse(string yaml)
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

        var step = new StepDefinition
        {
            Id = dto.Id?.Trim() ?? string.Empty, Title = dto.Title?.Trim() is { Length: > 0 } title ? title : dto.Id?.Trim() ?? string.Empty,
            Description = dto.Description?.Trim() ?? string.Empty, Icon = dto.Icon?.Trim() ?? string.Empty,
            Inputs = [.. (dto.Inputs ?? []).Select(i => new StepInput(i.Name?.Trim() ?? string.Empty, i.Type ?? StepValue.Text, i.Label?.Trim() is { Length: > 0 } label ? label : i.Name?.Trim() ?? string.Empty, i.Default, i.Required, i.Choices ?? []))],
            Results = [.. (dto.Results ?? []).Select(r => new StepResult(r.Name?.Trim() ?? string.Empty, r.Type ?? StepValue.Text))],
            Script = Text(dto.Script), Ask = Text(dto.Ask), After = Text(dto.After), Duties = Text(dto.Duties),
            ChangesFiles = dto.ChangesFiles, TimeoutMinutes = dto.TimeoutMinutes ?? 10, Keys = dto.Keys ?? [], Needs = dto.Needs ?? [],
        };
        var errors = step.Problems().ToList();
        if (dto.Kind != "Step")
        {
            errors.Insert(0, "kind must be 'Step'.");
        }

        return errors.Count == 0 ? step : throw new WorkflowParseException(errors);
    }

    public string ToYaml() => Writer.Serialize(new Dto
    {
        Kind = "Step", Id = this.Id, Title = this.Title, Description = Text(this.Description), Icon = Text(this.Icon),
        Inputs = [.. this.Inputs.Select(i => new InputDto { Name = i.Name, Type = i.Type, Label = i.Label == i.Name ? null : i.Label, Default = Text(i.Default), Required = i.IsRequired, Choices = [.. i.Choices] })],
        Results = [.. this.Results.Select(r => new ResultDto { Name = r.Name, Type = r.Type })],
        Script = Lines(this.Script), Ask = Lines(this.Ask), After = Lines(this.After), Duties = Lines(this.Duties),
        ChangesFiles = this.ChangesFiles, TimeoutMinutes = this.TimeoutMinutes, Keys = [.. this.Keys], Needs = [.. this.Needs],
    });

    /// <summary>The data of the paths of an SVG: letters and numbers only, so nothing in it can run or load something.</summary>
    public static string? IconOf(string svg)
    {
        var paths = string.Join(' ', SvgPath.Matches(svg).Select(m => m.Groups[1].Value.Trim()));
        return IconData.IsMatch(paths) ? paths : null;
    }

    public bool HasOwnIcon => IconData.IsMatch(this.Icon);

    /// <summary>What does not fit in the values a workflow gives.</summary>
    public IEnumerable<string> ProblemsOf(IReadOnlyDictionary<string, string> with) =>
        this.Inputs.Select(i => i.WhyNot(with.GetValueOrDefault(i.Name))).OfType<string>()
            .Concat(with.Keys.Where(k => this.Inputs.All(i => i.Name != k)).Select(k => $"there is no field '{k}'."));

    private IEnumerable<string> Problems()
    {
        if (!Key.IsMatch(this.Id))
        {
            yield return "'id' has 1 to 40 small letters, digits and hyphens.";
        }

        if (this.Title.Length > 60 || this.Description.Length > 300)
        {
            yield return "'title' has at most 60 characters, 'description' 300.";
        }

        if (this.Icon.Length > 0 && !this.HasOwnIcon && !IconName.IsMatch(this.Icon))
        {
            yield return "'icon' is a name of the set, or the data of a path such as 'M3 9h12'.";
        }

        if ((this.Script is null) == (this.Duties is null))
        {
            yield return "a step has either a 'script' (the system runs it) or 'duties' (an agent does them).";
        }

        if (this.Duties is not null && (this.Ask is not null || this.After is not null || this.Keys.Count > 0))
        {
            yield return "'ask', 'after' and 'keys' belong to a step with a script.";
        }

        if (this.After is not null && this.Ask is null)
        {
            yield return "'after' runs when a model was asked; it needs 'ask'.";
        }

        if (this.Ask is not null && this.Results.Count == 0)
        {
            yield return "'ask' needs 'results': they say what the model has to answer.";
        }

        if (new[] { this.Script, this.Ask, this.After, this.Duties }.Any(t => t?.Length > MaxScript))
        {
            yield return $"a text has at most {MaxScript} characters.";
        }

        if (this.TimeoutMinutes is < 1 or > 240)
        {
            yield return "'timeoutMinutes' is between 1 and 240.";
        }

        foreach (var key in this.Keys.Where(k => !KeyName.IsMatch(k)))
        {
            yield return $"the key '{key}' must be the name of a variable that begins with {KeyPrefix}.";
        }

        foreach (var label in this.Needs.Where(n => !Label.IsMatch(n)))
        {
            yield return $"'{label}' is no label of a runner.";
        }

        foreach (var name in this.Inputs.Select(i => i.Name).Concat(this.Results.Select(r => r.Name)).Where(n => !Name.IsMatch(n)))
        {
            yield return name.Length == 0 ? "an input or a result has no name." : $"the name '{name}' has small letters, digits and _, and begins with a letter.";
        }

        if (this.Inputs.Count > 20 || this.Results.Count > 20 || this.Inputs.DistinctBy(i => i.Name).Count() != this.Inputs.Count || this.Results.DistinctBy(r => r.Name).Count() != this.Results.Count)
        {
            yield return "a step has at most 20 inputs and 20 results, each with a name of its own.";
        }

        foreach (var input in this.Inputs)
        {
            if (!StepValue.Inputs.Contains(input.Type) || (input.Type == StepValue.Choice) != input.Choices.Count > 0)
            {
                yield return $"input '{input.Name}': type is one of {string.Join(", ", StepValue.Inputs)}, and only choice has 'choices'.";
            }
            else if (!string.IsNullOrWhiteSpace(input.Default) && input.WhyNot(input.Default) is { } reason)
            {
                yield return $"default of {reason}";
            }
        }

        foreach (var result in this.Results.Where(r => !StepValue.Results.Contains(r.Type)))
        {
            yield return $"result '{result.Name}': type is one of {string.Join(", ", StepValue.Results)}.";
        }
    }

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>A last line break makes the writer use a readable block.</summary>
    private static string? Lines(string? text) => Text(text)?.ReplaceLineEndings("\n") is not { } t ? null : t.Contains('\n') ? t + "\n" : t;

    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$")]
    public static partial Regex Key { get; }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex Name { get; }

    [GeneratedRegex("^STEP_[A-Z0-9_]{1,60}$")]
    public static partial Regex KeyName { get; }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$")]
    private static partial Regex Label { get; }

    [GeneratedRegex("^[a-z][a-z0-9-]{1,30}$")]
    private static partial Regex IconName { get; }

    [GeneratedRegex(@"^[Mm]\s*-?[0-9.][MmLlHhVvCcSsQqTtAaZzEe0-9.,+\-\s]{2,4000}$")]
    private static partial Regex IconData { get; }

    [GeneratedRegex("<path[^>]*?\\sd=[\"']([^\"']*)[\"']", RegexOptions.IgnoreCase)]
    private static partial Regex SvgPath { get; }

    private sealed class Dto
    {
        public string? Kind { get; set; }
        public string? Id { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Icon { get; set; }
        public List<InputDto>? Inputs { get; set; }
        public List<ResultDto>? Results { get; set; }
        [YamlMember(ScalarStyle = YamlDotNet.Core.ScalarStyle.Literal)] public string? Script { get; set; }
        [YamlMember(ScalarStyle = YamlDotNet.Core.ScalarStyle.Literal)] public string? Ask { get; set; }
        [YamlMember(ScalarStyle = YamlDotNet.Core.ScalarStyle.Literal)] public string? After { get; set; }
        [YamlMember(ScalarStyle = YamlDotNet.Core.ScalarStyle.Literal)] public string? Duties { get; set; }
        public bool ChangesFiles { get; set; }
        public int? TimeoutMinutes { get; set; }
        public List<string>? Keys { get; set; }
        public List<string>? Needs { get; set; }
    }

    private sealed class InputDto
    {
        public string? Name { get; set; }
        public string? Label { get; set; }
        public string? Type { get; set; }
        public string? Default { get; set; }
        public bool Required { get; set; }
        public List<string>? Choices { get; set; }
    }

    private sealed class ResultDto
    {
        public string? Name { get; set; }
        public string? Type { get; set; }
    }
}

/// <summary>A step type in the version a workflow names: changelog@3.</summary>
public sealed record StepUse(string Key, int Version)
{
    public static StepUse? Parse(string? text) =>
        text?.Trim().Split('@') is [var key, var version] && StepDefinition.Key.IsMatch(key) && int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? new StepUse(key, number) : null;

    public override string ToString() => $"{this.Key}@{this.Version}";
}
