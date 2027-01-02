namespace AgentFlowCode.Application.Processes;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;

/// <summary>What a rule is asked about.</summary>
/// <param name="Person">Who moves the ticket; null when the system does.</param>
/// <param name="Run">The last run of the ticket.</param>
public sealed record RuleCase(ProcessDefinition Process, BacklogItem Item, IReadOnlyList<BacklogItem> Backlog, string? Person, WorkflowRun? Run, string Value, DateOnly Today);

/// <param name="Takes">What stands behind the colon, or null.</param>
/// <param name="WhyNotAsync">What is missing, in words for the person who wants to move the ticket, or null.</param>
public sealed record ProcessRule(string Key, string Title, string? Takes, Func<RuleCase, CancellationToken, Task<string?>> WhyNotAsync);

/// <summary>Brings rules; each part of the program its own.</summary>
public interface IProcessRuleSource
{
    IEnumerable<ProcessRule> Rules { get; }
}

/// <summary>Every rule there is (ADR 0068).</summary>
public sealed class ProcessRules(IEnumerable<IProcessRuleSource> sources)
{
    private readonly Dictionary<string, ProcessRule> all = sources.SelectMany(s => s.Rules).ToDictionary(r => r.Key);

    public IReadOnlyCollection<ProcessRule> All => this.all.Values;

    public string? WhyNoRule(string rule)
    {
        var (key, value) = Split(rule);
        return !this.all.TryGetValue(key, out var found) ? $"there is no rule '{key}'; there are: {string.Join(", ", this.all.Keys)}."
            : found.Takes is { } takes && value.Length == 0 ? $"the rule '{key}' needs the {takes}, as {key}:<{takes}>."
            : found.Takes is null && value.Length > 0 ? $"the rule '{key}' takes no value." : null;
    }

    /// <returns>What is missing, one line each.</returns>
    public async Task<IReadOnlyList<string>> CheckAsync(IEnumerable<string> rules, RuleCase about, CancellationToken cancellationToken)
    {
        var missing = new List<string>();
        foreach (var (key, value) in rules.Select(Split))
        {
            if (!this.all.TryGetValue(key, out var rule))
            {
                missing.Add($"The rule '{key}' does not exist.");
            }
            else if (await rule.WhyNotAsync(about with { Value = value }, cancellationToken) is { } why)
            {
                missing.Add(why);
            }
        }

        return missing;
    }

    private static (string Key, string Value) Split(string rule) =>
        rule.IndexOf(':', StringComparison.Ordinal) is > 0 and var at ? (rule[..at].Trim(), rule[(at + 1)..].Trim()) : (rule.Trim(), string.Empty);
}

/// <summary>The rules that hold for any kind of work.</summary>
public sealed class TicketRules : IProcessRuleSource
{
    public IEnumerable<ProcessRule> Rules =>
    [
        Rule("described", "It says what is wanted", c => string.IsNullOrWhiteSpace(c.Item.Description) ? "The ticket has no description." : null),
        Rule("approved", "A person agrees", c => c.Person is null ? "A person has to agree." : null),
        Rule("dependencies-done", "What it waits for is done", c => Open(c, c.Backlog.Where(i => c.Item.DependsOn.Contains(i.Id)), "It waits for")),
        Rule("children-done", "Its parts are done", c => Open(c, c.Backlog.Where(i => i.ParentId == c.Item.Id), "These parts are open:")),
        Rule("run-succeeded", "The last run succeeded", c => c.Run?.State == RunState.Completed ? null : c.Run is null ? "No workflow has worked on it." : "The last run did not succeed."),
        Rule("in-cycle", "It is planned for the current cycle", c => c.Process.Rhythm is { } rhythm && c.Item.Wave is { } wave && wave <= rhythm.CycleOf(c.Today) ? null : "It is not planned for the current cycle."),
    ];

    private static string? Open(RuleCase about, IEnumerable<BacklogItem> others, string words) =>
        others.Where(i => i.State is not (BacklogItemState.Done or BacklogItemState.Closed)).Select(BacklogPlan.KeyOf).ToList() is { Count: > 0 } open ? $"{words} {string.Join(", ", open)}." : null;

    private static ProcessRule Rule(string key, string title, Func<RuleCase, string?> whyNot) => new(key, title, null, (about, _) => Task.FromResult(whyNot(about)));
}
