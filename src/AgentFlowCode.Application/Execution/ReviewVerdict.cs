namespace AgentFlowCode.Application.Execution;

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>One finding of a review; only blocking ones send the work back.</summary>
public sealed record ReviewFinding(string Title, string? Detail, bool? Blocking);

/// <summary>Where the run goes after the review findings were consolidated.</summary>
public enum FindingsDecision
{
    /// <summary>The step failed for good; the failure edge is taken (ADR 0042).</summary>
    GiveUp,

    /// <summary>No blocking findings: on to the next step.</summary>
    Continue,

    /// <summary>Blocking findings: back to the loop target.</summary>
    Loop,

    /// <summary>A person decides: the rounds are used up or a verdict is missing.</summary>
    Ask,
}

/// <summary>
/// The verdict of one or more reviews (ADR 0031). Reviewers hand it over as a
/// fenced <c>review-findings</c> JSON block; <see cref="Extract"/> takes it
/// out. A review without a readable verdict is incomplete: it never counts
/// as passed.
/// </summary>
public sealed partial record ReviewVerdict(IReadOnlyList<ReviewFinding> Findings, bool IsIncomplete = false)
{
    /// <summary>Instruction for real agents whose findings the next step consolidates.</summary>
    public const string Instruction = """
        After your review, report your findings. A finding is blocking only when
        the change must not go on without a fix. End your answer with exactly
        one block in this form; use an empty list when you found nothing:
        ```review-findings
        {"findings": [{"title": "short finding", "detail": "where it is, why it matters and how to fix it", "blocking": true}]}
        ```
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record Report(IReadOnlyList<ReviewFinding>? Findings);

    public IEnumerable<ReviewFinding> Blocking => this.Findings.Where(f => f.Blocking == true);

    /// <summary>Splits a review into its text and its verdict. The last block counts.</summary>
    public static (string Content, ReviewVerdict Verdict) Extract(string answer)
    {
        if (Block().Matches(answer).LastOrDefault() is not { } match || Parse(match.Groups["json"].Value) is not { } verdict)
        {
            return (answer, new ReviewVerdict([], IsIncomplete: true));
        }

        return (answer.Remove(match.Index, match.Length).Trim(), verdict);
    }

    /// <summary>One verdict for several reviews; a missing one makes it incomplete.</summary>
    public static ReviewVerdict? Combine(IReadOnlyList<ReviewVerdict?> verdicts) => verdicts.All(v => v is null)
        ? null
        : new ReviewVerdict([.. verdicts.SelectMany(v => v?.Findings ?? [])], verdicts.Any(v => v is null or { IsIncomplete: true }));

    /// <summary>Renders the block <see cref="Extract"/> reads.</summary>
    public string ToBlock() => $"```review-findings\n{JsonSerializer.Serialize(new Report(this.Findings), JsonOptions)}\n```";

    /// <summary>The findings as a list, blocking ones first.</summary>
    public string Describe()
    {
        var text = new StringBuilder();
        foreach (var finding in this.Findings.OrderByDescending(f => f.Blocking == true))
        {
            text.Append(finding.Blocking == true ? "- [blocking] " : "- [note] ").Append(finding.Title)
                .Append(string.IsNullOrWhiteSpace(finding.Detail) ? string.Empty : $": {finding.Detail}").Append('\n');
        }

        return text.ToString().TrimEnd();
    }

    private static ReviewVerdict? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Report>(json, JsonOptions)?.Findings is { } findings
                && findings.All(f => f is { Blocking: not null } && !string.IsNullOrWhiteSpace(f.Title))
                    ? new ReviewVerdict(findings)
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"```review-findings\s*\n(?<json>.*?)\n\s*```", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();
}
