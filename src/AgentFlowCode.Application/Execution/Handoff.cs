namespace AgentFlowCode.Application.Execution;

using System.Text.RegularExpressions;

/// <summary>
/// The short hand-over an agent writes at the end of its own answer (ADR
/// 0033): the specialist who did the work says what the next ones must know.
/// It costs no extra model call.
/// </summary>
internal static partial class Handoff
{
    public const int MaxLength = 4000;

    public const string Instruction = """
        End your answer with a hand-over for the next specialists, at most 15
        short lines, in exactly this form and without code blocks inside:
        ```handoff
        Result: what you produced or decided
        Decisions: what you settled and why
        Open: what is unfinished, unsure or not checked
        ```
        """;

    /// <summary>
    /// Takes the hand-over out of an answer. Without one the start of the
    /// answer stands in, so a forgetful model does not break the chain.
    /// </summary>
    public static (string Content, string Summary) Extract(string answer)
    {
        if (Block().Matches(answer).LastOrDefault() is not { } match)
        {
            return (answer, Cap(answer, 1500));
        }

        return (answer.Remove(match.Index, match.Length).Trim(), Cap(match.Groups["text"].Value.Trim(), MaxLength));
    }

    private static string Cap(string text, int length) => text.Length <= length ? text : text[..length] + "…";

    [GeneratedRegex(@"```handoff\s*\n(?<text>.*?)\n\s*```", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();
}
