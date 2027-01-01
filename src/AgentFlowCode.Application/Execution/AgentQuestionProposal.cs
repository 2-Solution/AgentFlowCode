namespace AgentFlowCode.Application.Execution;

using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>One option an agent proposes, with its reasoning.</summary>
public sealed record ProposedChoice(string Label, string? Detail);

/// <summary>
/// The option question an agent phrased itself (ADR 0029): after reading the
/// requirement it lists two to four concrete ways to go on and names the one
/// it recommends. Agents hand it over as a fenced <c>agent-question</c> JSON
/// block in their answer; <see cref="Extract"/> takes that block out.
/// </summary>
public sealed partial record AgentQuestionProposal(
    string? Question, IReadOnlyList<ProposedChoice> Choices, string? Recommended)
{
    public const int MinChoices = 2;
    public const int MaxChoices = 4;
    public const int MaxLabelLength = 200;
    public const int MaxDetailLength = 1000;
    public const int MaxQuestionLength = 2000;

    /// <summary>Instruction for real agents whose node sets <c>question.agentChoices</c>.</summary>
    public const string Instruction = """
        After your answer, ask the user to decide the most important open point.
        Propose 2 to 4 concrete, mutually exclusive options and recommend one.
        End your answer with exactly one block in this form:
        ```agent-question
        {"question": "...", "choices": [{"label": "short option", "detail": "what it means and why"}], "recommended": "label of the option you recommend"}
        ```
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Splits an agent answer into its text and the proposed question. An
    /// answer without a usable block is returned unchanged with no proposal,
    /// so the question declared in the workflow applies.
    /// </summary>
    public static (string Content, AgentQuestionProposal? Proposal) Extract(string answer)
    {
        var match = Block().Match(answer);
        if (!match.Success || Parse(match.Groups["json"].Value) is not { } proposal)
        {
            return (answer, null);
        }

        return (answer.Remove(match.Index, match.Length).Trim(), proposal);
    }

    /// <summary>Renders the block <see cref="Extract"/> reads.</summary>
    public string ToBlock() => $"```agent-question\n{JsonSerializer.Serialize(this, JsonOptions)}\n```";

    private static AgentQuestionProposal? Parse(string json)
    {
        AgentQuestionProposal? raw;
        try
        {
            raw = JsonSerializer.Deserialize<AgentQuestionProposal>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        var choices = (raw?.Choices ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c?.Label))
            .Select(c => new ProposedChoice(c.Label.Trim(), Cap(c.Detail, MaxDetailLength)))
            .DistinctBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (choices.Count is < MinChoices or > MaxChoices || choices.Any(c => c.Label.Length > MaxLabelLength))
        {
            return null;
        }

        var recommended = choices.FirstOrDefault(
            c => string.Equals(c.Label, raw!.Recommended?.Trim(), StringComparison.OrdinalIgnoreCase))?.Label;
        return new AgentQuestionProposal(Cap(raw!.Question, MaxQuestionLength), choices, recommended);
    }

    private static string? Cap(string? text, int length)
    {
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length <= length ? text : text[..length];
    }

    [GeneratedRegex(@"```agent-question\s*\n(?<json>.*?)\n\s*```", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();
}
