namespace AgentFlowCode.Application.Execution;

using System.Security.Cryptography;
using System.Text;

/// <summary>
/// What every agent of one run has to know (ADR 0033): the task, the user's
/// answers and the approved plan word for word, plus the hand-over each
/// specialist wrote. One instance per run, shared by its executors; the
/// branches of a parallel block use it at the same time.
/// </summary>
public sealed class RunDossier(string title, string description)
{
    private const string ImplementerRole = "implementer";

    /// <summary>The repository coding agents work on, if the project has one (ADR 0034).</summary>
    public RunRepository? Repository { get; init; }

    /// <summary>The backlog item of the task, if it has one.</summary>
    public RunItem? Item { get; init; }

    public string? LastAnswer
    {
        get
        {
            lock (this.gate)
            {
                return this.answers.Count == 0 ? null : this.answers[^1].Answer;
            }
        }
    }

    /// <summary>The finished steps of the run; null where nothing is kept (ADR 0039).</summary>
    public RunJournal? Journal { get; set; }

    /// <summary>Does the work of a step, or takes its answer from the journal.</summary>
    public Task<string> RunStepAsync(string nodeId, string briefing, Func<Task<string>> work) =>
        this.Journal?.RunAsync(nodeId, briefing, work) ?? work();

    /// <summary>The commit whose commands passed in a check step of this run (ADR 0035).</summary>
    public string? CheckedCommit { get; set; }

    public PullRequest? PullRequest { get; set; }

    public bool IsMerged { get; set; }

    /// <summary>
    /// False when something changed after the last review, null when no step reviews.
    /// A resumed run comes to the same result, as its steps play in the same order.
    /// </summary>
    public bool? IsReviewed { get; private set; }

    public void NoteReview() => this.IsReviewed = true;

    public void NoteChange() => this.IsReviewed = this.IsReviewed is null ? null : false;

    /// <summary>True when a step of the workflow works with several implementers.</summary>
    public bool SplitsWork { get; set; }

    /// <summary>The own step types the workflow uses, by name and version (ADR 0066).</summary>
    public IReadOnlyDictionary<string, WorkflowModeling.StepDefinition> StepTypes { get; init; } = new Dictionary<string, WorkflowModeling.StepDefinition>();

    /// <summary>Results of own steps, as step.name.</summary>
    public IReadOnlyDictionary<string, string> StepResults
    {
        get
        {
            lock (this.gate)
            {
                return new Dictionary<string, string>(this.stepResults, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public void SetResults(string nodeId, IReadOnlyDictionary<string, string> results)
    {
        lock (this.gate)
        {
            foreach (var (name, value) in results)
            {
                this.stepResults[$"{nodeId}.{name}"] = value;
            }
        }
    }

    /// <summary>How the orchestrator split the work.</summary>
    public IReadOnlyList<WorkPackage> Packages { get; set; } = [];

    /// <summary>The project with the stages, if the task has one.</summary>
    public Guid? ProjectId { get; init; }

    public Guid TaskId { get; init; }

    public string Title => title;

    /// <summary>The backlog this run works on or has its ticket from; null without one.</summary>
    public Backlogs.BacklogWork? Backlog { get; init; }

    /// <summary>Keeps which tools the agents used (ADR 0067).</summary>
    public IToolUseStore? ToolUses { get; init; }

    public IToolServers? ToolServers { get; init; }

    /// <summary>Parts that were commented on the ticket already.</summary>
    public HashSet<string> Posted { get; } = [];

    /// <summary>What a person reading the ticket wants to know and was not told yet.</summary>
    public (string? Text, IReadOnlyList<string> Parts) TicketComment()
    {
        lock (this.gate)
        {
            var work = this.entries.FindLast(e => string.Equals(e.Role, ImplementerRole, StringComparison.OrdinalIgnoreCase));
            (string Heading, string? Text)[] all =
            [
                ("Approved plan", this.Plan),
                ("Result", work?.Summary),
                (this.PullRequest?.IsBranch == true ? "Branch" : "Pull request", this.PullRequest is { } pull ? this.IsMerged ? $"{pull.Url} (merged)" : pull.Url : null),
            ];
            var open = all.Where(p => !string.IsNullOrWhiteSpace(p.Text))
                .Select(p => (p.Heading, Text: p.Text!.Trim(), Key: p.Heading + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p.Text!.Trim())))[..12]))
                .Where(p => !this.Posted.Contains(p.Key)).ToList();
            if (open.Count == 0)
            {
                return (null, []);
            }

            var text = string.Join("\n\n", open.Select(p => $"## {p.Heading}\n\n{p.Text}"));

            // A name in the text of an agent must not call people.
            text = (text.Length > 20_000 ? text[..20_000] + "…" : text).Replace("@", "@\u200b", StringComparison.Ordinal);
            return ($"AgentFlowCode:\n\n{text}", [.. open.Select(p => p.Key)]);
        }
    }

    /// <summary>Takes files for a person; null where nothing is kept.</summary>
    public IRunResults? Results { get; init; }

    public Guid RunId { get; init; }

    /// <summary>Who approved the work as it is now.</summary>
    public Stages.StageApproval? Approval { get; set; }

    /// <summary>Title and text of the pull request.</summary>
    public (string Title, string Body) PullRequestText()
    {
        lock (this.gate)
        {
            var work = this.entries.FindLast(e => string.Equals(e.Role, ImplementerRole, StringComparison.OrdinalIgnoreCase));
            return (title, $"{description}\n\n## Changes\n\n{work?.Summary}".Trim());
        }
    }

    private readonly Lock gate = new();
    private readonly Dictionary<string, string> stepResults = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string NodeId, string Question, string Answer)> answers = [];
    private readonly List<Entry> entries = [];
    private readonly List<(string NodeId, string Content)> plans = [];

    private string? Plan => this.plans.Count == 0 ? null : string.Join("\n\n", this.plans.Select(p => p.Content));

    private sealed record Entry(string NodeId, string Role, string Output, string Summary);

    /// <summary>True once a person approved the plan.</summary>
    public bool HasPlan
    {
        get
        {
            lock (this.gate)
            {
                return this.plans.Count > 0;
            }
        }
    }

    public void AddAnswer(string nodeId, string question, string answer)
    {
        lock (this.gate)
        {
            this.answers.Add((nodeId, question, answer));
        }
    }

    /// <summary>Keeps the latest result of a step; an earlier round of the same step is replaced.</summary>
    public void AddResult(string nodeId, string role, string output, string summary)
    {
        lock (this.gate)
        {
            this.entries.RemoveAll(e => e.NodeId == nodeId);
            this.entries.Add(new Entry(nodeId, role, output, summary));
            if (string.Equals(role, ImplementerRole, StringComparison.OrdinalIgnoreCase))
            {
                this.Approval = null; // Nobody has seen this change yet.
            }
        }
    }

    /// <summary>What lies before the person who approves; a sent back plan is replaced by the next one.</summary>
    /// <param name="nodeId">The approval; each one adds its part, such as requirements and design.</param>
    /// <param name="content">Null when the person sent it back.</param>
    public void SetPlan(string nodeId, string? content)
    {
        lock (this.gate)
        {
            var known = this.plans.FindIndex(p => p.NodeId == nodeId);
            if (known < 0 && this.entries.Exists(e => string.Equals(e.Role, ImplementerRole, StringComparison.OrdinalIgnoreCase)))
            {
                return; // An approval of finished work is no plan.
            }

            if (known >= 0)
            {
                this.plans.RemoveAt(known);
            }

            if (content is not null)
            {
                this.plans.Insert(known < 0 ? this.plans.Count : known, (nodeId, content));
            }
        }
    }

    /// <summary>The briefing of one step.</summary>
    /// <param name="nodeId">The step that starts.</param>
    /// <param name="input">What the step before it handed on.</param>
    public string BriefFor(string nodeId, FlowMessage input)
    {
        lock (this.gate)
        {
            var brief = new StringBuilder();
            Section(brief, "Task", string.IsNullOrWhiteSpace(description) ? title : $"{title}\n\n{description}");
            Section(brief, "Backlog", this.Backlog?.Briefing);
            Section(brief, "Decisions of the user", string.Join('\n', this.answers.Select(a => $"- [{a.NodeId}] {a.Question} -> {a.Answer}")));
            Section(brief, "Approved plan", this.Plan);

            // The plan travels in the message that leaves the approval, too.
            var previous = input.Content == title ? string.Empty : input.Content;
            foreach (var (_, approved) in this.plans.Where(p => p.Content.Length > 0))
            {
                previous = previous.Replace(approved, string.Empty, StringComparison.Ordinal).Trim();
            }

            var own = this.entries.Find(e => e.NodeId == nodeId);
            var others = this.entries.Where(e => e != own && !this.plans.Exists(p => p.Content == e.Output) && !previous.Contains(e.Output, StringComparison.Ordinal)).ToList();
            Section(
                brief,
                "Hand-overs of the steps before (their own account; check it before you rely on it)",
                string.Join("\n\n", others.Select(e => $"### {e.NodeId} ({e.Role})\n{e.Summary}")));

            // Who reviews or verifies needs the work itself, not only its summary.
            foreach (var work in others.Where(e => string.Equals(e.Role, ImplementerRole, StringComparison.OrdinalIgnoreCase)))
            {
                Section(brief, $"Latest result of {work.NodeId}", work.Output);
            }

            if (own is not null && !previous.Contains(own.Output, StringComparison.Ordinal))
            {
                Section(brief, "Your own last result", own.Output);
            }

            Section(brief, input.IsFollowUp ? "Work on this now" : "Result of the step before", previous);
            return brief.ToString().TrimEnd();
        }
    }

    private static void Section(StringBuilder brief, string heading, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            brief.Append("# ").Append(heading).Append("\n\n").Append(text.Trim()).Append("\n\n");
        }
    }
}
