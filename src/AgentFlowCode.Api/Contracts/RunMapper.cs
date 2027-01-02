namespace AgentFlowCode.Api.Contracts;

using System.Text.Json;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

// ---------------------------------------------------------------------------
// Request DTOs
// ---------------------------------------------------------------------------

/// <summary>Create-task request: a task references a project and a backlog item;
/// the workflow is derived from the item's type through the backlog wiring
/// (ADR 0013) and never chosen by the task itself.</summary>
public sealed record CreateTaskRequest(
    Guid ProjectId,
    Guid BacklogItemId,
    string Title,
    string Description,
    string? BaseBranch = null);

/// <summary>
/// Answer-question request: a choice question is answered with
/// <see cref="Choice"/> (one of the declared choices), a free-text question
/// (ADR 0024) with <see cref="Answer"/> (typed text, trimmed, non-empty,
/// at most 4000 characters). Exactly one of the two is used. A choice
/// question with the free-text fallback (ADR 0029) accepts either field.
/// </summary>
public sealed record AnswerQuestionRequest(string? Choice, string? Answer = null);

/// <summary>Start-run request (optional task description override).</summary>
public sealed record StartRunRequest(string? Description);

// ---------------------------------------------------------------------------
// Response DTOs
// ---------------------------------------------------------------------------

public sealed record TaskDto(
    Guid Id,
    string Title,
    string Description,
    DateTimeOffset CreatedAt,
    Guid? ProjectId,
    Guid? WorkflowCatalogId,
    Guid? BacklogItemId,
    string? ProjectName,
    string? WorkflowName,
    string? WorkflowId,
    string? WorkflowTitle,
    string State = "Created",
    Guid? BacklogId = null,
    TaskRunDto? Run = null,
    string? BaseBranch = null,
    /// <summary>What started it, when no person did (ADR 0065).</summary>
    string? StartedBy = null);

/// <summary>Where the latest run of a task stands.</summary>
public sealed record TaskRunDto(string State, string? Step, DateTimeOffset Since);

public sealed record GraphNodeDto(
    string Id,
    string Title,
    string Role,
    string AgentName,
    string Harness,
    bool HasQuestion,
    string State,
    bool IsParallel = false,
    /// <summary>True when the node's question expects a typed answer (ADR 0024).</summary>
    bool IsFreeTextQuestion = false,
    /// <summary>True when the node's choice question also accepts typed free text (ADR 0029).</summary>
    bool AllowsFreeText = false,
    /// <summary>True when the step asks only if it has to (ADR 0031).</summary>
    bool AsksOnlyIfNeeded = false);

public sealed record GraphEdgeDto(string From, string To, string? Label, bool IsLoop);

public sealed record GraphDto(
    string WorkflowId,
    string Title,
    string Description,
    string TriggerKind,
    IReadOnlyList<GraphNodeDto> Nodes,
    IReadOnlyList<GraphEdgeDto> Edges,
    string Mermaid);

public sealed record NodeRunDto(
    Guid Id,
    string NodeId,
    string Title,
    string Role,
    string State,
    int Iteration,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? Output,
    string? ErrorMessage);

/// <summary>
/// A question of a run. <see cref="RecommendedChoice"/> is the choice the
/// agent recommends (ADR 0029, null when none); <see cref="AllowsFreeText"/>
/// true means the question accepts a typed answer besides its choices.
/// </summary>
public sealed record QuestionDto(
    Guid Id,
    string NodeId,
    string Prompt,
    IReadOnlyList<string> Choices,
    string Mode,
    string? Answer,
    DateTimeOffset AskedAt,
    DateTimeOffset? AnsweredAt,
    bool AutoAnswered,
    string? RecommendedChoice = null,
    bool AllowsFreeText = false,
    /// <summary>The agent's reasoning per choice, when it proposed the choices (ADR 0029).</summary>
    IReadOnlyDictionary<string, string>? ChoiceDetails = null,
    string? AnsweredBy = null)
{
    /// <summary>True when the user may answer with typed text (ADR 0024/0029).</summary>
    public bool AcceptsFreeText => this.Choices.Count == 0 || this.AllowsFreeText;
}

/// <summary>What a step was given and what it answered (ADR 0039).</summary>
/// <param name="HandOver">The part of the answer meant for the next steps.</param>
public sealed record RunStepDto(
    Guid Id,
    string NodeId,
    int Number,
    string Briefing,
    string Answer,
    string HandOver,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt);

public sealed record RunEventDto(
    Guid Id,
    string? NodeId,
    string Type,
    string Message,
    DateTimeOffset Timestamp);

public sealed record RunDto(
    Guid Id,
    Guid TaskId,
    string State,
    string? CurrentNodeId,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    string? FinalOutput,
    string? ErrorMessage,
    GraphDto Graph,
    IReadOnlyList<NodeRunDto> Nodes,
    IReadOnlyList<QuestionDto> Questions,
    IReadOnlyList<RunEventDto> Events,
    int WorkflowRevision = 0);

public sealed record ValidationProblemDto(IReadOnlyList<string> Errors);

/// <summary>Response of task creation: the task plus the started run.</summary>
public sealed record TaskCreatedResponse(TaskDto Task, Guid RunId, string RunState);

/// <summary>Response of an explicit run start.</summary>
public sealed record RunStartedResponse(Guid RunId, string RunState);

// ---------------------------------------------------------------------------
// Mapping
// ---------------------------------------------------------------------------

/// <summary>Maps domain aggregates to API DTOs (graph model included).</summary>
public static class RunMapper
{
    public static TaskRunDto? ToDto(Application.TaskProgress? run) => run is null ? null : new(run.State.ToString(), run.Step, run.Since);

    public static TaskDto ToTaskDto(TaskItem task) => new(
        task.Id,
        task.Title,
        task.Description,
        task.CreatedAt,
        task.ProjectId,
        task.WorkflowId,
        task.BacklogItemId,
        task.Project?.Name,
        task.Workflow?.Name,
        task.Workflow?.WorkflowId,
        task.Workflow?.Title,
        task.State.ToString(),
        task.BacklogId,
        BaseBranch: task.BaseBranch,
        StartedBy: task.StartedBy);

    public static RunDto ToRunDto(WorkflowRun run, WorkflowGraph graph)
    {
        var states = run.NodeRuns.ToDictionary(n => n.NodeId, n => n.State);
        var mermaid = MermaidExporter.Export(graph, states, run.CurrentNodeId);
        var graphDto = ToGraphDto(graph, states, run.CurrentNodeId);

        return new RunDto(
            run.Id,
            run.TaskId,
            run.State.ToString(),
            run.CurrentNodeId,
            run.StartedAt,
            run.CompletedAt,
            run.FinalOutput,
            run.ErrorMessage,
            graphDto,
            run.NodeRuns
                .Select(n => new NodeRunDto(
                    n.Id, n.NodeId, n.Title, n.Role, n.State.ToString(), n.Iteration,
                    n.StartedAt, n.CompletedAt, n.Output, n.ErrorMessage))
                .ToList(),
            run.Questions
                .OrderBy(q => q.AskedAt)
                .Select(ToQuestionDto)
                .ToList(),
            run.Events
                .OrderBy(e => e.Timestamp)
                .Select(e => new RunEventDto(e.Id, e.NodeId, e.Type, e.Message, e.Timestamp))
                .ToList(),
            run.WorkflowRevision);
    }

    public static QuestionDto ToQuestionDto(AgentQuestion question) => new(
        question.Id, question.NodeId, question.Prompt,
        JsonSerializer.Deserialize<IReadOnlyList<string>>(question.ChoicesJson) ?? [],
        question.Mode.ToString(), question.Answer, question.AskedAt, question.AnsweredAt,
        question.AutoAnswered, question.RecommendedChoice, question.AllowFreeText,
        question.ChoiceDetailsJson is null
            ? null
            : JsonSerializer.Deserialize<IReadOnlyDictionary<string, string>>(question.ChoiceDetailsJson),
        question.AnsweredBy);

    /// <summary>Maps the renderable graph model to its DTO (without run state).</summary>
    public static GraphDto ToGraphDto(WorkflowGraph graph) => ToGraphDto(graph, null, null);

    private static GraphDto ToGraphDto(
        WorkflowGraph graph,
        IReadOnlyDictionary<string, NodeRunState>? states,
        string? activeNodeId)
    {
        return new GraphDto(
            graph.Id,
            graph.Title,
            graph.Description,
            graph.TriggerKind,
            graph.Nodes
                .Select(n => new GraphNodeDto(
                    n.Id, n.Title, n.Role, n.AgentName, n.Harness, n.HasQuestion,
                    states?.GetValueOrDefault(n.Id).ToString() ?? NodeRunState.Pending.ToString(),
                    n.IsParallel, n.IsFreeTextQuestion, n.AllowsFreeText, n.AsksOnlyIfNeeded))
                .ToList(),
            graph.Edges
                .Select(e => new GraphEdgeDto(e.From, e.To, e.Label, e.IsLoop))
                .ToList(),
            MermaidExporter.Export(graph, states, activeNodeId));
    }
}
