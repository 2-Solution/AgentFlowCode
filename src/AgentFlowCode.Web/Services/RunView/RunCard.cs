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
    public string Badge => this.State.Replace('_', ' ');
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
            kind switch
            {
                RunCardKind.Approval => "Human approval",
                RunCardKind.System => "System step",
                _ => HarnessName(node.Harness),
            },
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
        node.AsksOnlyIfNeeded ? "asks if unclear" : node.IsFreeTextQuestion ? "asks free text" : "asks you";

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

    public static RunCardKind KindOf(GraphNodeDto node)
    {
        // The last step is a person's once it asks for a confirmation (ADR 0031).
        if (Is(node.AgentName, "approval") || Is(node.Role, "approval") || (Is(node.Role, "terminal") && node.HasQuestion))
        {
            return RunCardKind.Approval;
        }

        return Is(node.Role, "system") || Is(node.Role, "consolidate") || Is(node.Role, "consolidator") || Is(node.Role, "terminal")
            ? RunCardKind.System
            : RunCardKind.Agent;
    }

    /// <summary>The harness name a person reads.</summary>
    public static string HarnessName(string harness) => harness.Trim().ToLowerInvariant() switch
    {
        "" or "-" => "No harness",
        "stub" => "Stub agent",
        "claude" => "Claude Code",
        "codex" => "Codex",
        "copilot" => "GitHub Copilot",
        "gemini" => "Gemini CLI",
        "opencode" => "OpenCode",
        "inference" => "Inference system",
        "system" => "System",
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
