using AgentFlowCode.Api.Contracts;

namespace AgentFlowCode.Web.Services.RunView;

/// <summary>What a card of the run canvas stands for (ADR 0030).</summary>
public enum RunCardKind
{
    /// <summary>A step an agent works on.</summary>
    Agent,

    /// <summary>A step a person decides.</summary>
    Approval,

    /// <summary>A step the workflow itself carries out.</summary>
    System,
}

/// <summary>State names of the run canvas; they are the CSS classes of the cards and badges.</summary>
public static class RunCardState
{
    public const string Pending = "PENDING";
    public const string Running = "RUNNING";
    public const string WaitingForUser = "WAITING_FOR_USER";
    public const string WaitingForApproval = "WAITING_FOR_APPROVAL";
    public const string Completed = "COMPLETED";
    public const string Failed = "FAILED";

    /// <summary>True while the node is the one the run sits on.</summary>
    public static bool IsLive(string? state) => state is Running || IsWaiting(state);

    /// <summary>True while the node waits for a person.</summary>
    public static bool IsWaiting(string? state) => state is WaitingForUser or WaitingForApproval;
}

/// <summary>Everything a card of the run canvas shows.</summary>
public sealed record RunCard(
    string Id,
    string Title,
    string Subtitle,
    RunCardKind Kind,
    string State,
    string Harness,
    string AgentName,
    int Iteration,
    string? Message,
    string? Error,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    IReadOnlyList<string> Choices,
    string? Asks = null,
    bool Selected = false,
    bool AcceptsFeedback = false)
{
    /// <summary>The state as the badge writes it ("WAITING FOR USER").</summary>
    public string Badge => this.State switch
    {
        RunCardState.WaitingForUser => L.T("WAITING FOR USER"),
        RunCardState.WaitingForApproval => L.T("WAITING FOR APPROVAL"),
        RunCardState.Completed => L.T("COMPLETED"),
        RunCardState.Running => L.T("RUNNING"),
        RunCardState.Failed => L.T("FAILED"),
        RunCardState.Pending => L.T("PENDING"),
        var other => other.Replace('_', ' '),
    };

    /// <summary>The usual choices of an approval in the language of the person; what a workflow or an agent calls its own way stays.</summary>
    public static string Choice(string choice) => choice switch
    {
        "approve" => L.T("Approve"),
        "revise" => L.T("Revise"),
        "reject" => L.T("Reject"),
        "" => choice,
        _ => char.ToUpperInvariant(choice[0]) + choice[1..],
    };
}

/// <summary>Maps the run DTOs to the cards of the run canvas. Pure functions.</summary>
public static class RunCardMapper
{
    public static RunCard Map(
        GraphNodeDto node,
        IReadOnlyList<NodeRunDto>? runs,
        IReadOnlyList<QuestionDto>? questions,
        string? selectedNodeId = null)
    {
        var run = runs?.LastOrDefault(r => r.NodeId == node.Id);
        var kind = KindOf(node);
        var open = OpenQuestion(node.Id, questions);
        var byCard = kind == RunCardKind.Approval && open is not null && IsCardDecision(open);
        return new RunCard(
            node.Id,
            node.Title,
            kind == RunCardKind.Agent ? HarnessName(node.Harness) : StepActors.Word(kind),
            kind,
            StateOf(run?.State ?? node.State, byCard),
            node.Harness,
            node.AgentName,
            run?.Iteration ?? 0,
            run?.Output,
            run?.ErrorMessage,
            run?.StartedAt,
            run?.CompletedAt,
            byCard ? open!.Choices : [],
            node.HasQuestion && kind == RunCardKind.Agent ? Asks(node) : null,
            node.Id == selectedNodeId,
            byCard && open!.AllowsFreeText);
    }

    private static string Asks(GraphNodeDto node) =>
        node.AsksOnlyIfNeeded ? L.T("asks if unclear") : node.IsFreeTextQuestion ? L.T("asks free text") : L.T("asks you");

    /// <summary>The unanswered question of a node, if any.</summary>
    public static QuestionDto? OpenQuestion(string nodeId, IReadOnlyList<QuestionDto>? questions) =>
        questions?.FirstOrDefault(q => q.Answer is null && q.NodeId == nodeId);

    /// <summary>
    /// The open question the dialog over the canvas asks. An approval is
    /// decided on its card instead, so it never covers the canvas.
    /// </summary>
    public static QuestionDto? DialogQuestion(GraphDto graph, IReadOnlyList<QuestionDto> questions) =>
        questions.FirstOrDefault(q => q.Answer is null
            && !(IsCardDecision(q) && graph.Nodes.Any(n => n.Id == q.NodeId && KindOf(n) == RunCardKind.Approval)));

    public static RunCardKind KindOf(GraphNodeDto node) => StepActors.Of(node.Role, node.AgentName, node.HasQuestion);

    /// <summary>The harness name a person reads.</summary>
    public static string HarnessName(string harness) => harness.Trim().ToLowerInvariant() switch
    {
        "" or "-" => L.T("No harness"),
        "stub" => L.T("Stub agent"),
        "claude" => "Claude Code",
        "codex" => "Codex",
        "copilot" => L.T("GitHub Copilot"),
        "gemini" => "Gemini CLI",
        "opencode" => "OpenCode",
        "inference" => L.T("Inference server"),
        "system" => L.T("System"),
        var other => other,
    };

    private static string StateOf(string? raw, bool approval) => NormalizedState(raw) switch
    {
        "running" => RunCardState.Running,
        "waitingforuser" or "paused" => approval ? RunCardState.WaitingForApproval : RunCardState.WaitingForUser,
        "completed" => RunCardState.Completed,
        "failed" => RunCardState.Failed,
        _ => RunCardState.Pending,
    };

    private static string NormalizedState(string? raw) => raw?.Trim().ToLowerInvariant() ?? string.Empty;

    private static bool IsCardDecision(QuestionDto question) => question.Choices.Count > 0;

    private static bool Is(string value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
