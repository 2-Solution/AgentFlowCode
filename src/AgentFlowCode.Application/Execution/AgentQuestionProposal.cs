namespace AgentFlowCode.Application.Execution;

using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>One option an agent proposes, with its reasoning.</summary>
public sealed record ProposedChoice(string Label, string? Detail);

/// <summary>
/// An option question an agent phrased itself (ADR 0029): where the
/// requirement is unclear it lists two to four concrete ways to go on and
/// names the one it recommends; with no open points it asks nothing (ADR 0031). Agents hand it over as a fenced <c>agent-question</c> JSON
/// block in their answer; <see cref="Extract"/> takes that block out.
/// </summary>
public sealed partial record AgentQuestionProposal(
    string? Question, IReadOnlyList<ProposedChoice> Choices, string? Recommended)
{
    private const string Fence = "```agent-question";

    public const int MinChoices = 2;
    public const int MaxChoices = 4;
    public const int MaxLabelLength = 200;
    public const int MaxDetailLength = 1000;
    public const int MaxQuestionLength = 2000;

    /// <summary>Instruction for real agents whose node sets <c>question.agentChoices</c>.</summary>
    public const string Instruction = """
        First check whether the requirement is clear. If it is, do not ask; just
        finish your work. Ask the user only about what you cannot decide from
        the requirement and what you were given. For every such point propose 2
        to 4 concrete, mutually exclusive options and recommend one. Put each
        question in its own block of this form at the end of your answer:
        ```agent-question
        {"question": "...", "choices": [{"label": "short option", "detail": "what it means and why"}], "recommended": "label of the option you recommend"}
        ```
        You get the answers and then finish your work.
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Splits an agent answer into its text and the questions it asks. No
    /// block means the agent has no open points. A block that cannot be used
    /// stays in the text and is reported, so a question never gets lost.
    /// </summary>
    public static (string Content, IReadOnlyList<AgentQuestionProposal> Proposals, bool IsUnreadable) Extract(string answer)
    {
        var proposals = new List<AgentQuestionProposal>();
        var content = Block().Replace(answer, match =>
        {
            if (Parse(match.Groups["json"].Value) is not { } proposal)
            {
                return match.Value;
            }

            proposals.Add(proposal);
            return string.Empty;
        });
        var unreadable = content.Contains(Fence, StringComparison.Ordinal);
        return (proposals.Count == 0 ? answer : content.Trim(), proposals, unreadable);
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
