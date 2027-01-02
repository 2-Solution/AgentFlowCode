namespace AgentFlowCode.Application.WorkflowModeling;

/// <summary>A way out of a decision step: taken when <paramref name="When"/> is <paramref name="Is"/>.</summary>
public sealed record FlowCase(string When, string Is, string To)
{
    public string Label => $"{this.When}: {this.Is}";
}

/// <summary>
/// Where the run goes after a step (ADR 0042). Without it the next step of
/// the list follows, so a simple workflow stays a list.
/// </summary>
public sealed record StepFlow
{
    /// <summary>In place of a step: the run ends here.</summary>
    public const string End = "end";

    /// <summary>The step that follows, or <see cref="End"/>; null is the next one in the list. The "else" of a decision.</summary>
    public string? Next { get; init; }

    /// <summary>Ways out of a decision step, checked in order.</summary>
    public IReadOnlyList<FlowCase> Cases { get; init; } = [];

    /// <summary>An agent step: where a failure leads; null ends the run.</summary>
    public string? OnFailure { get; init; }

    /// <summary>A system step: where it leads when the rounds are used up; null ends the run.</summary>
    public string? OnGiveUp { get; init; }

    /// <summary>An agent step: it fails when it takes longer.</summary>
    public int? TimeoutMinutes { get; init; }

    /// <summary>Labels the runner must have that does the step, such as "windows" (ADR 0060).</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    public bool IsDefault => this is { Next: null, Cases.Count: 0, OnFailure: null, OnGiveUp: null, TimeoutMinutes: null, Needs.Count: 0 };
}

/// <summary>What a decision can look at.</summary>
public static class DecisionSubject
{
    /// <summary>The last answer of a person in this run.</summary>
    public const string Answer = "answer";

    /// <summary>"blocking" or "none": the findings of the review right before.</summary>
    public const string Findings = "findings";

    public const string Label = "label";

    /// <summary>Type of the backlog item: bug, story, ...</summary>
    public const string Type = "type";

    /// <summary>At least one changed file fits the pattern.</summary>
    public const string Files = "files";

    /// <summary>Every changed file fits the pattern.</summary>
    public const string OnlyFiles = "onlyFiles";

    /// <summary>At least this many changed lines.</summary>
    public const string Size = "size";

    /// <summary>A result of an own step: step.name=value (ADR 0066).</summary>
    public const string Result = "result";

    public static readonly IReadOnlyList<string> All = [Type, Label, Answer, Findings, Files, OnlyFiles, Size, Result];
}

public enum FlowLinkKind
{
    /// <summary>The normal way on, or the "else" of a decision.</summary>
    Next,
    Case,

    /// <summary>A failure; back for another round or forward.</summary>
    Failure,

    /// <summary>The rounds are used up.</summary>
    GiveUp,
}

/// <summary>One connection between two top-level steps; <paramref name="To"/> is null where the run ends.</summary>
public sealed record FlowLink(string From, string? To, FlowLinkKind Kind, string? Label, bool IsLoop, int CaseIndex = -1);

/// <summary>The connections of a list of steps; the one place that knows what follows what.</summary>
public static class FlowLinks
{
    public sealed record Step(string Id, StepFlow Flow, string? SystemFailure, bool IsDecision, string? ReviewLoop);

    public static IReadOnlyList<Step> StepsOf(WorkflowSpec spec) =>
        [.. spec.Nodes.Select(n => new Step(n.Id, n.Flow, n.System?.OnFailure, n.IsDecision, n.Question?.LoopTarget))];

    public static IReadOnlyList<Step> StepsOf(WorkflowDefinitionModel model) =>
        [.. model.Actions.Select(a => new Step(a.Id, a.Flow, a.System?.OnFailure, a.IsDecision, a.Question?.LoopTarget))];

    public static IReadOnlyList<FlowLink> Of(IReadOnlyList<Step> steps)
    {
        var links = new List<FlowLink>();
        for (var i = 0; i < steps.Count; i++)
        {
            var (id, flow, systemFailure, isDecision, _) = steps[i];
            var next = flow.Next ?? (i + 1 < steps.Count ? steps[i + 1].Id : StepFlow.End);
            links.AddRange(flow.Cases.Select((c, n) => new FlowLink(id, Target(c.To), FlowLinkKind.Case, c.Label, false, n)));
            links.Add(new FlowLink(id, Target(next), FlowLinkKind.Next, isDecision ? "else" : null, false));
            if ((systemFailure ?? flow.OnFailure) is { } failure)
            {
                links.Add(new FlowLink(id, Target(failure), FlowLinkKind.Failure, "failed", IndexOf(steps, failure) is var at && at >= 0 && at <= i));
            }

            if (flow.OnGiveUp is { } giveUp)
            {
                links.Add(new FlowLink(id, Target(giveUp), FlowLinkKind.GiveUp, "gave up", false));
            }
        }

        return links;
    }

    /// <summary>Steps no connection leads to from the first one.</summary>
    public static IReadOnlyList<string> Unreached(IReadOnlyList<Step> steps)
    {
        if (steps.Count == 0)
        {
            return [];
        }

        var links = Of(steps);
        var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steps[0].Id };
        var open = new Queue<string>([steps[0].Id]);
        while (open.TryDequeue(out var id))
        {
            foreach (var to in links.Where(l => Same(l.From, id)).Select(l => l.To).Append(steps.FirstOrDefault(s => Same(s.Id, id))?.ReviewLoop).OfType<string>())
            {
                if (reached.Add(to))
                {
                    open.Enqueue(to);
                }
            }
        }

        return [.. steps.Select(s => s.Id).Where(id => !reached.Contains(id))];
    }

    public static int IndexOf(IReadOnlyList<Step> steps, string id)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            if (Same(steps[i].Id, id))
            {
                return i;
            }
        }

        return -1;
    }

    public static bool IsEnd(string? id) => Same(id, StepFlow.End);

    private static string? Target(string id) => IsEnd(id) ? null : id;

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
