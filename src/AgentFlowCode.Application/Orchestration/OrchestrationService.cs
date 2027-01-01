namespace AgentFlowCode.Application.Orchestration;

using System.Collections.Concurrent;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Logging;

/// <summary>
/// Starts and steers runs of declarative workflows on top of the Microsoft
/// Agent Framework execution engine. Node/question state is derived from MAF
/// workflow events (executor invoked/completed, request info, output), stored
/// via <see cref="IRunPersistence"/> and pushed to clients via
/// <see cref="IRunEventBroadcaster"/>.
/// </summary>
public sealed class OrchestrationService(
    IMafWorkflowFactory workflowFactory,
    IInferenceSystemRegistry inferenceRegistry,
    IRunPersistence persistence,
    IRunEventBroadcaster broadcaster,
    ILogger<OrchestrationService> logger) : IOrchestrationService
{
    private readonly ConcurrentDictionary<Guid, RunContext> _runs = new();

    // ------------------------------------------------------------------ start

    public async Task<WorkflowRun> StartRunAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = await persistence.GetTaskAsync(taskId, cancellationToken)
            ?? throw new InvalidOperationException($"Task '{taskId}' does not exist.");

        if (task.Workflow is null)
        {
            throw new InvalidOperationException($"Task '{taskId}' has no workflow assigned.");
        }

        var resolution = new InferenceResolution(
            await inferenceRegistry.LoadAllAsync(cancellationToken),
            await inferenceRegistry.GetDefaultAsync(cancellationToken));

        var load = new WorkflowLoader(workflowFactory).Load(task.Workflow.Yaml, resolution);

        var run = new WorkflowRun
        {
            TaskId = task.Id,
            State = RunState.Running,
            CurrentNodeId = load.Graph.Nodes[0].Id,
        };

        foreach (var node in load.Graph.Nodes)
        {
            run.NodeRuns.Add(new NodeRun
            {
                RunId = run.Id,
                NodeId = node.Id,
                Title = node.Title,
                Role = node.Role,
                State = NodeRunState.Pending,
            });
        }

        await persistence.AddRunAsync(run, cancellationToken);

        var context = new RunContext { RunId = run.Id, Graph = load.Graph, Run = run };
        _runs[run.Id] = context;

        await this.AddEventAsync(context, null, RunEventTypes.RunStarted, $"Run started for workflow '{load.Graph.Title}'.");

        // CA2016 (accepted finding): RunStreamingAsync has no CancellationToken
        // overload (only a session-id overload); the run is not bound to the
        // request token. The consume loop below subscribes the run's own
        // cancellation source via WatchStreamAsync instead.
        //
        // The default in-process environment delivers the targets of a
        // fan-out edge within one superstep concurrently (Task.WhenAll over
        // receivers), which is what the parallel grammar's branches rely on
        // (ADR 0017).
        var handle = await InProcessExecution.RunStreamingAsync(
            load.Workflow, new FlowMessage("task", task.Title));
        context.Handle = handle;

        context.Consuming = true;
        _ = Task.Run(() => this.ConsumeLoopAsync(context), CancellationToken.None);

        logger.LogInformation("Started run {RunId} of task {TaskId} (workflow {WorkflowId})", run.Id, task.Id, load.Graph.Id);
        return run;
    }

    // ----------------------------------------------------------------- answer

    public async Task<AgentQuestion> AnswerQuestionAsync(
        Guid runId, Guid questionId, string answer, CancellationToken cancellationToken = default)
    {
        var context = _runs.TryGetValue(runId, out var live)
            ? live
            : throw new InvalidOperationException($"Run '{runId}' is not active.");

        await context.Lock.WaitAsync(cancellationToken);
        try
        {
            var run = context.Run;
            var question = run.Questions.FirstOrDefault(q => q.Id == questionId)
                ?? throw new InvalidOperationException($"Question '{questionId}' does not exist in run '{runId}'.");

            if (question.Answer is not null)
            {
                throw new InvalidOperationException($"Question '{questionId}' has already been answered.");
            }

            if (context.PendingRequest is null || context.PendingQuestionId != questionId)
            {
                throw new InvalidOperationException($"Question '{questionId}' is not the open question of run '{runId}'.");
            }

            var spec = context.Graph.FindQuestion(question.NodeId)
                ?? throw new InvalidOperationException($"No question spec for node '{question.NodeId}'.");

            if (spec.IsFreeText)
            {
                // Free-text question (ADR 0024): the typed answer, trimmed,
                // non-empty and capped.
                answer = ValidateFreeText(answer);
            }
            else if (spec.Choices.Contains(answer, StringComparer.OrdinalIgnoreCase))
            {
                // A declared choice; compare against the declared spelling.
                answer = spec.Choices.First(c => string.Equals(c, answer, StringComparison.OrdinalIgnoreCase));
            }
            else if (spec.AllowFreeText)
            {
                // Choice question with free-text fallback (ADR 0027): the
                // answer is neither a choice, so it is the typed fallback.
                answer = ValidateFreeText(answer);
            }
            else
            {
                throw new InvalidQuestionChoiceException(
                    $"Choice '{answer}' is not allowed; allowed: {string.Join(", ", spec.Choices)}.");
            }

            var request = context.PendingRequest;
            question.Answer = answer;
            question.AnsweredAt = DateTimeOffset.UtcNow;
            var node = run.NodeRuns.FirstOrDefault(n => n.NodeId == question.NodeId);
            node?.State = NodeRunState.Completed;
            run.State = RunState.Running;
            context.PendingRequest = null;
            context.PendingQuestionId = null;

            await persistence.SaveRunAsync(run, cancellationToken);
            await this.AddEventAsync(
                context, question.NodeId, RunEventTypes.QuestionAnswered,
                $"Question '{question.Prompt}' answered.");

            // Revive the run outside the lock; restart the consume loop if the
            // previous enumeration ended while the question was open.
            var consuming = context.Consuming;
            if (!consuming)
            {
                context.Consuming = true;
                _ = Task.Run(() => this.ConsumeLoopAsync(context), CancellationToken.None);
            }

            await context.Handle!.SendResponseAsync(request.CreateResponse(answer));

            return question;
        }
        finally
        {
            context.Lock.Release();
        }
    }

    // -------------------------------------------------------------- event loop

    private async Task ConsumeLoopAsync(RunContext context)
    {
        try
        {
            var handle = context.Handle
                ?? throw new InvalidOperationException("Run handle is missing.");

            await foreach (var evt in handle.WatchStreamAsync(context.Cts.Token))
            {
                await this.HandleEventAsync(context, evt);

                if (evt is WorkflowOutputEvent)
                {
                    // Workflow completed; stop consuming.
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // run cancelled - nothing to do
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} failed with an unhandled error", context.RunId);
            await this.MarkRunFailedAsync(context, ex.Message);
        }
        finally
        {
            context.Consuming = false;
        }
    }

    private async Task HandleEventAsync(RunContext context, WorkflowEvent evt)
    {
        switch (evt)
        {
            case ExecutorInvokedEvent invoked when this.IsNode(context, invoked.ExecutorId):
                await this.OnNodeStartedAsync(context, invoked.ExecutorId);
                break;

            case ExecutorCompletedEvent completed when this.IsNode(context, completed.ExecutorId):
                await this.OnNodeCompletedAsync(context, completed.ExecutorId, completed.Data);
                break;

            case RequestInfoEvent request:
                await this.OnQuestionRaisedAsync(context, request);
                break;

            case WorkflowOutputEvent output:
                await this.OnRunCompletedAsync(context, output);
                break;

            case ExecutorFailedEvent failed when this.IsNode(context, failed.ExecutorId):
                await this.OnNodeFailedAsync(context, failed.ExecutorId, failed.Data?.ToString() ?? "unknown failure");
                break;

            case WorkflowErrorEvent error:
                await this.MarkRunFailedAsync(context, error.Data?.ToString() ?? "unknown workflow error");
                break;
        }
    }

    private bool IsNode(RunContext context, string executorId) =>
        context.Graph.FindNode(executorId) is not null;

    // ------------------------------------------------------------- transitions

    private async Task OnNodeStartedAsync(RunContext context, string nodeId)
    {
        await context.Lock.WaitAsync(context.Cts.Token);
        try
        {
            var node = RequireNode(context, nodeId);
            if (node.State == NodeRunState.Completed)
            {
                node.Iteration++;
            }

            node.State = NodeRunState.Running;
            node.StartedAt = DateTimeOffset.UtcNow;
            node.ErrorMessage = null;
            context.Run.CurrentNodeId = nodeId;
            context.Run.State = RunState.Running;

            await persistence.SaveRunAsync(context.Run, context.Cts.Token);
            await this.AddEventAsync(context, nodeId, RunEventTypes.NodeStarted, $"Node '{nodeId}' started (iteration {node.Iteration + 1}).");
        }
        finally
        {
            context.Lock.Release();
        }
    }

    private async Task OnNodeCompletedAsync(RunContext context, string nodeId, object? data)
    {
        await context.Lock.WaitAsync(context.Cts.Token);
        try
        {
            var node = RequireNode(context, nodeId);
            node.State = NodeRunState.Completed;
            node.CompletedAt = DateTimeOffset.UtcNow;
            node.Output = data is FlowMessage flow ? flow.Content : data?.ToString();

            await persistence.SaveRunAsync(context.Run, context.Cts.Token);
            await this.AddEventAsync(context, nodeId, RunEventTypes.NodeCompleted, $"Node '{nodeId}' completed.");
        }
        finally
        {
            context.Lock.Release();
        }
    }

    private async Task OnNodeFailedAsync(RunContext context, string nodeId, string error)
    {
        await context.Lock.WaitAsync(context.Cts.Token);
        try
        {
            var node = RequireNode(context, nodeId);
            node.State = NodeRunState.Failed;
            node.ErrorMessage = error;
            context.Run.State = RunState.Failed;
            context.Run.ErrorMessage = error;
            context.Run.CompletedAt = DateTimeOffset.UtcNow;

            await persistence.SaveRunAsync(context.Run, context.Cts.Token);
            await this.AddEventAsync(context, nodeId, RunEventTypes.NodeFailed, $"Node '{nodeId}' failed: {error}");
        }
        finally
        {
            context.Lock.Release();
        }
    }

    private async Task OnQuestionRaisedAsync(RunContext context, RequestInfoEvent request)
    {
        var portId = request.Request.PortInfo.PortId;
        var nodeId = QuestionNodeId(portId);
        var spec = context.Graph.FindQuestion(nodeId);

        if (spec is null)
        {
            logger.LogWarning("Run {RunId}: request from unknown port {PortId}", context.RunId, portId);
            return;
        }

        await context.Lock.WaitAsync(context.Cts.Token);
        try
        {
            var node = RequireNode(context, nodeId);
            var openQuestions = context.Run.Questions.Count(q => q.NodeId == nodeId && q.Answer is null);
            var asked = context.Run.Questions.Count(q => q.NodeId == nodeId);

            var mode = spec.Mode;
            var maxLoopsReached = asked >= spec.MaxLoops;
            // Free-text questions (ADR 0024) have no default to answer with,
            // so they always wait for a human regardless of mode/maxLoops
            // (the parser already rejects auto mode for them).
            var autoAnswer = !spec.IsFreeText && (mode == QuestionMode.Auto || maxLoopsReached);

            var question = new AgentQuestion
            {
                RunId = context.Run.Id,
                NodeId = nodeId,
                Prompt = spec.Prompt,
                ChoicesJson = System.Text.Json.JsonSerializer.Serialize(spec.Choices),
                Mode = mode,
                RecommendedChoice = spec.RecommendedChoice,
                AllowFreeText = spec.AllowFreeText,
            };
            context.Run.Questions.Add(question);
            context.Run.CurrentNodeId = nodeId;

            if (autoAnswer)
            {
                var reason = maxLoopsReached && mode != QuestionMode.Auto
                    ? $" (max loops of {spec.MaxLoops} reached, answered with default)"
                    : string.Empty;
                await this.AnswerOpenWithDefaultAsync(context, question, spec, request, reason);
            }
            else
            {
                node.State = NodeRunState.WaitingForUser;
                context.Run.State = mode == QuestionMode.Pause ? RunState.Paused : RunState.WaitingForUser;
                context.PendingRequest = request.Request;
                context.PendingQuestionId = question.Id;

                // The engine parks a requesting request until a response
                // arrives, and a self-looped question (its loop target is
                // the node itself) parks forever on a request that no later
                // answer can still release. Answer it with the default the
                // moment it is raised — the loop is spent anyway — while
                // the question itself stays open for the user; the real
                // answer then only has to arrive while the run waits at the
                // looped-to node, before the allowance runs out.
                var isSelfLoop = string.Equals(spec.LoopTarget, nodeId, StringComparison.OrdinalIgnoreCase);
                if (asked > 0 || openQuestions > 0)
                {
                    Console.WriteLine("REASK " + nodeId + " asked=" + asked + " open=" + openQuestions + " run=" + context.RunId.ToString("N")[..8]);
                }
                if (isSelfLoop)
                {
                    // Record the open question, then release the parked
                    // request right away so the engine loops the node around
                    // and raises a fresh question.
                    context.PendingRequest = request.Request;
                    context.PendingQuestionId = question.Id;
                    node.State = NodeRunState.WaitingForUser;
                    context.Run.State = mode == QuestionMode.Pause ? RunState.Paused : RunState.WaitingForUser;
                    await persistence.SaveRunAsync(context.Run, context.Cts.Token);
                    await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionRaised,
                        $"Question '{spec.Prompt}' ({mode}) raised at node '{nodeId}'.");

                    var defaultChoice = !string.IsNullOrEmpty(spec.DefaultChoice)
                        ? spec.DefaultChoice
                        : spec.Choices.FirstOrDefault() ?? string.Empty;
                    await context.Handle!.SendResponseAsync(request.Request.CreateResponse(defaultChoice));
                    return;
                }

                await persistence.SaveRunAsync(context.Run, context.Cts.Token);
                await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionRaised,
                    $"Question '{spec.Prompt}' ({mode}) raised at node '{nodeId}'.");

                if (mode == QuestionMode.Pause)
                {
                    await this.AddEventAsync(context, nodeId, RunEventTypes.RunPaused,
                        $"Run parked at node '{nodeId}' (pause mode).");
                }
            }

        }
        finally
        {
            context.Lock.Release();
        }
    }

    /// <summary>
    /// Answers the open question of <paramref name="request"/> with the
    /// question's default and records the raised/answered event pair. Holds
    /// the context lock (called from the locked event handlers).
    /// </summary>
    private async Task AnswerOpenWithDefaultAsync(
        RunContext context, AgentQuestion question, WorkflowGraphQuestion spec, RequestInfoEvent request, string reason)
    {
        var nodeId = question.NodeId;
        question.Answer = spec.DefaultChoice;
        question.AnsweredAt = DateTimeOffset.UtcNow;
        question.AutoAnswered = true;
        context.Run.State = RunState.Running;
        context.PendingRequest = null;
        context.PendingQuestionId = null;

        await persistence.SaveRunAsync(context.Run, context.Cts.Token);
        await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionRaised,
            $"Question '{spec.Prompt}' raised at node '{nodeId}'.");
        await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionAnswered,
            $"Question '{spec.Prompt}' auto-answered with '{spec.DefaultChoice}'{reason}.");

        if (context.Handle is not null)
        {
            await context.Handle.SendResponseAsync(request.Request.CreateResponse(spec.DefaultChoice));
        }
    }

    private async Task OnRunCompletedAsync(RunContext context, WorkflowOutputEvent output)
    {
        await context.Lock.WaitAsync(context.Cts.Token);
        try
        {
            context.Run.State = RunState.Completed;
            context.Run.CompletedAt = DateTimeOffset.UtcNow;
            context.Run.FinalOutput = output.Data?.ToString();
            context.PendingRequest = null;
            context.PendingQuestionId = null;

            await persistence.SaveRunAsync(context.Run, context.Cts.Token);
            await this.AddEventAsync(context, null, RunEventTypes.RunCompleted,
                $"Run completed: {context.Run.FinalOutput}");

            _runs.TryRemove(context.RunId, out _);
        }
        finally
        {
            context.Lock.Release();
        }
    }

    private async Task MarkRunFailedAsync(RunContext context, string error)
    {
        await context.Lock.WaitAsync();
        try
        {
            if (context.Run.State == RunState.Completed)
            {
                return;
            }

            context.Run.State = RunState.Failed;
            context.Run.ErrorMessage = error;
            context.Run.CompletedAt = DateTimeOffset.UtcNow;

            foreach (var node in context.Run.NodeRuns.Where(n => n.State == NodeRunState.Running))
            {
                node.State = NodeRunState.Failed;
                node.ErrorMessage = error;
            }

            await persistence.SaveRunAsync(context.Run);
            await this.AddEventAsync(context, null, RunEventTypes.RunFailed, $"Run failed: {error}");

            _runs.TryRemove(context.RunId, out _);
        }
        finally
        {
            context.Lock.Release();
        }
    }

    // ------------------------------------------------------------------ events

    private async Task AddEventAsync(RunContext context, string? nodeId, string type, string message)
    {
        var evt = new RunEvent
        {
            RunId = context.RunId,
            NodeId = nodeId,
            Type = type,
            Message = message,
        };

        context.Run.Events.Add(evt);
        await persistence.SaveRunAsync(context.Run);

        try
        {
            await broadcaster.BroadcastAsync(evt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Broadcasting run event failed (run {RunId})", context.RunId);
        }
    }

    // ------------------------------------------------------------------ helpers

    private static NodeRun RequireNode(RunContext context, string nodeId) =>
        context.Run.NodeRuns.FirstOrDefault(n => n.NodeId == nodeId)
            ?? throw new InvalidOperationException($"No node run for '{nodeId}' in run '{context.RunId}'.");

    /// <summary>Validates a typed free-text answer (trimmed, non-empty, capped — ADR 0024/0026).</summary>
    private static string ValidateFreeText(string answer)
    {
        answer = answer.Trim();
        if (answer.Length == 0)
        {
            throw new InvalidQuestionAnswerException("A free-text answer must not be empty.");
        }

        if (answer.Length > InvalidQuestionAnswerException.MaxLength)
        {
            throw new InvalidQuestionAnswerException(
                $"A free-text answer must be at most {InvalidQuestionAnswerException.MaxLength} characters.");
        }

        return answer;
    }

    private static string QuestionNodeId(string portId) => portId.EndsWith("#q", StringComparison.Ordinal)
        ? portId[..^2]
        : portId;
}
