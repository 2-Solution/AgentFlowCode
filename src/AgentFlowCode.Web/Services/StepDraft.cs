namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Application.WorkflowModeling;

/// <summary>A step type while somebody edits it in the form (ADR 0066).</summary>
public sealed class StepDraft
{
    private static readonly char[] Separators = [',', ' ', '\n', ';'];

    public sealed class Field
    {
        public string Name { get; set; } = string.Empty;

        public string Label { get; set; } = string.Empty;

        public string Type { get; set; } = StepValue.Text;

        public string? Default { get; set; }

        public bool IsRequired { get; set; }

        public string Choices { get; set; } = string.Empty;
    }

    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public bool IsAgent { get; set; }

    public bool AsksModel { get; set; }

    public string? Script { get; set; }

    public string? Ask { get; set; }

    public string? After { get; set; }

    public string? Duties { get; set; }

    public bool ChangesFiles { get; set; }

    public int TimeoutMinutes { get; set; } = 10;

    public string Keys { get; set; } = string.Empty;

    public string Needs { get; set; } = string.Empty;

    public List<Field> Inputs { get; private init; } = [];

    public List<Field> Results { get; private init; } = [];

    public static StepDraft Of(StepDefinition type) => new()
    {
        Id = type.Id, Title = type.Title, Description = type.Description, Icon = type.Icon, IsAgent = type.IsAgent, AsksModel = type.AsksModel,
        Script = type.Script, Ask = type.Ask, After = type.After, Duties = type.Duties, ChangesFiles = type.ChangesFiles, TimeoutMinutes = type.TimeoutMinutes,
        Keys = string.Join(", ", type.Keys), Needs = string.Join(", ", type.Needs),
        Inputs = [.. type.Inputs.Select(i => new Field { Name = i.Name, Label = i.Label == i.Name ? string.Empty : i.Label, Type = i.Type, Default = i.Default, IsRequired = i.IsRequired, Choices = string.Join(", ", i.Choices) })],
        Results = [.. type.Results.Select(r => new Field { Name = r.Name, Type = r.Type })],
    };

    /// <summary>What is not shown, such as the script of a step an agent does, is left out.</summary>
    public StepDefinition ToDefinition() => new()
    {
        Id = this.Id.Trim(), Title = this.Title.Trim(), Description = this.Description.Trim(), Icon = this.Icon.Trim(),
        Inputs = [.. this.Inputs.Select(i => new StepInput(i.Name.Trim(), i.Type, i.Label.Trim() is { Length: > 0 } label ? label : i.Name.Trim(), i.Default, i.IsRequired,
            i.Type == StepValue.Choice ? i.Choices.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : []))],
        Results = [.. this.Results.Select(r => new StepResult(r.Name.Trim(), r.Type))],
        Script = this.IsAgent ? null : this.Script, Ask = this.IsAgent || !this.AsksModel ? null : this.Ask, After = this.IsAgent || !this.AsksModel ? null : this.After,
        Duties = this.IsAgent ? this.Duties : null, ChangesFiles = this.ChangesFiles, TimeoutMinutes = this.TimeoutMinutes,
        Keys = this.IsAgent ? [] : this.Keys.Split(Separators, StringSplitOptions.RemoveEmptyEntries), Needs = this.Needs.Split(Separators, StringSplitOptions.RemoveEmptyEntries),
    };

    /// <summary>A key for a title: "Write the changelog" becomes write-the-changelog.</summary>
    public static string KeyOf(string title)
    {
        var key = string.Join('-', new string([.. title.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '-');
        return key.Length > 40 ? key[..40].TrimEnd('-') : key;
    }
}
