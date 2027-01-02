namespace AgentFlowCode.Application.Orchestration;

using System.Collections.Concurrent;
using System.Text.Json;
using AgentFlowCode.Application.Backlogs;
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
    ILogger<OrchestrationService> logger,
    IRunResults? results = null,
    BacklogServices? backlogs = null,
    IStepTypeStore? stepTypes = null,
    IToolUseStore? toolUses = null,
    IToolServers? toolServers = null) : IOrchestrationService
{
    private readonly ConcurrentDictionary<Guid, RunContext> _runs = new();
    private readonly SemaphoreSlim resumeGate = new(1, 1);
    private volatile bool stopping;

    // ------------------------------------------------------------------ start

    public async Task<WorkflowRun> StartRunAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = await persistence.GetTaskAsync(taskId, cancellationToken)
            ?? throw new InvalidOperationException($"Task '{taskId}' does not exist.");

        if (task.Workflow is null)
        {
            throw new InvalidOperationException($"Task '{taskId}' has no workflow assigned.");
        }

        if (task.BacklogItem is { WorkedBy: BacklogWorker.Person })
        {
            throw new InvalidOperationException("A person does this item. Give it to the agents first.");
        }

        var runId = Guid.NewGuid();
        var (load, dossier) = await this.LoadAsync(task, runId, task.Workflow.Yaml, [], cancellationToken);

        var run = new WorkflowRun
        {
            Id = runId,
            TaskId = task.Id,
            WorkflowYaml = task.Workflow.Yaml,
            WorkflowRevision = task.Workflow.Revision,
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

        var context = new RunContext { RunId = run.Id, Graph = load.Graph, Run = run, Dossier = dossier };
        _runs[run.Id] = context;

        await this.AddEventAsync(context, null, RunEventTypes.RunStarted, $"Run started for workflow '{load.Graph.Title}'.");

        await this.LaunchAsync(context, load.Workflow, task.Title);

        logger.LogInformation("Started run {RunId} of task {TaskId} (workflow {WorkflowId})", run.Id, task.Id, load.Graph.Id);
        return run;
    }

    /// <summary>
    /// Goes on with a run this process does not hold: after a restart, or
    /// after a step failed (ADR 0039). The workflow is played from the start;
    /// finished steps and answered questions are taken from the store.
    /// </summary>
    public async Task ResumeRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        await this.resumeGate.WaitAsync(cancellationToken);
        try
        {
            var run = await persistence.GetRunAsync(runId, cancellationToken)
                ?? throw new InvalidOperationException($"Run '{runId}' does not exist.");
            if (run.State == RunState.Completed || (_runs.ContainsKey(runId) && run.State != RunState.Failed))
            {
                throw new InvalidOperationException($"Run '{runId}' is not interrupted.");
            }

            if (run.WorkflowYaml.Length == 0)
            {
                throw new InvalidOperationException("This run is older than the journal of steps and cannot go on; start a new one.");
            }

            var task = await persistence.GetTaskAsync(run.TaskId, cancellationToken)
                ?? throw new InvalidOperationException($"Task '{run.TaskId}' does not exist.");
            var steps = await persistence.ListStepsAsync(runId, cancellationToken);
            var (load, dossier) = await this.LoadAsync(task, runId, run.WorkflowYaml, steps, cancellationToken);

            var context = new RunContext { RunId = runId, Graph = load.Graph, Run = run, Dossier = dossier };
            foreach (var group in run.Events
                .Where(e => e.NodeId is not null && e.Type is RunEventTypes.NodeStarted or RunEventTypes.NodeCompleted)
                .GroupBy(e => (e.NodeId!, e.Type)))
            {
                context.Replayed[group.Key] = group.Count();
            }

            context.KnownQuestions = [.. run.Questions.OrderBy(q => q.AskedAt)];
            foreach (var node in run.NodeRuns.Where(n => n.State == NodeRunState.Failed))
            {
                node.State = NodeRunState.Running;
                node.ErrorMessage = null;
            }

            var open = run.Questions.FirstOrDefault(q => q.Answer is null);
            run.State = open is null ? RunState.Running : open.Mode == QuestionMode.Pause ? RunState.Paused : RunState.WaitingForUser;
            run.ErrorMessage = null;
            run.CompletedAt = null;
            _runs[runId] = context;
            await this.AddEventAsync(context, null, RunEventTypes.RunResumed, "Run resumed; finished steps are not done again.");
            await this.LaunchAsync(context, load.Workflow, task.Title);
            logger.LogInformation("Resumed run {RunId} with {Steps} finished steps", runId, steps.Count);
        }
        finally
        {
            this.resumeGate.Release();
        }
    }

    /// <summary>Goes on with every run a restart interrupted; one that cannot go on says why.</summary>
    public async Task ResumeOpenRunsAsync(CancellationToken cancellationToken = default)
    {
        foreach (var runId in await persistence.ListOpenRunsAsync(cancellationToken))
        {
            if (_runs.ContainsKey(runId))
            {
                continue;
            }

            try
            {
                await this.ResumeRunAsync(runId, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "Run {RunId} could not be resumed", runId);
                if (await persistence.GetRunAsync(runId, cancellationToken) is { } run)
                {
                    run.State = RunState.Failed;
                    run.ErrorMessage = $"The run was interrupted by a restart. {e.Message}";
                    run.CompletedAt = DateTimeOffset.UtcNow;
                    await persistence.SaveRunAsync(run, cancellationToken);
                }
            }
        }
    }

    /// <summary>The process ends: what breaks now is no failure of the run.</summary>
    public void Stop() => this.stopping = true;

    private async Task<(WorkflowLoadResult Load, RunDossier Dossier)> LoadAsync(
        TaskItem task, Guid runId, string yaml, IReadOnlyList<RunStep> steps, CancellationToken cancellationToken)
    {
        var resolution = new InferenceResolution(
            await inferenceRegistry.LoadAllAsync(cancellationToken),
            await inferenceRegistry.GetDefaultAsync(cancellationToken));
        var backlog = await this.BacklogWorkAsync(task, runId, cancellationToken);
        var repository = RepositoryOf(task, backlog);
        var dossier = new RunDossier(task.Title, task.Description)
        {
            Repository = repository is null ? null : RunRepository.Of(runId, repository, task.BaseBranch),
            Item = task.BacklogItem is null ? null : new RunItem(task.BacklogItem.ItemTypeName, task.BacklogItem.Labels),
            ProjectId = task.ProjectId,
            TaskId = task.Id,
            RunId = runId,
            Results = results,
            Backlog = backlog,
            ToolUses = toolUses,
            ToolServers = toolServers,
            StepTypes = await OwnStepTypes.ForAsync(stepTypes, new WorkflowYamlParser().Parse(yaml), cancellationToken),
            Journal = new RunJournal(runId, steps, step => this.stopping
                ? throw new OperationCanceledException("The process ends; the step is done again after the restart.")
                : persistence.AddStepAsync(step)),
        };
        return (new WorkflowLoader(workflowFactory).Load(yaml, resolution, dossier), dossier);
    }

    public async Task<RunRepository?> RepositoryOfAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (await persistence.GetRunAsync(runId, cancellationToken) is not { } run || await persistence.GetTaskAsync(run.TaskId, cancellationToken) is not { } task)
        {
            return null;
        }

        var repository = RepositoryOf(task, await this.BacklogWorkAsync(task, runId, cancellationToken));
        return repository is null ? null : RunRepository.Of(runId, repository, task.BaseBranch);
    }

    private static ProjectRepository? RepositoryOf(TaskItem task, BacklogWork? backlog)
    {
        var repositories = task.Project?.Repositories.Where(r => !string.IsNullOrWhiteSpace(r.Location)).OrderBy(r => r.Name, StringComparer.Ordinal).ToList() ?? [];
        if (task.BacklogItem?.RepositoryId is { } chosen && repositories.All(r => r.Id != chosen))
        {
            throw new InvalidOperationException("The repository of this ticket is not in the project any more.");
        }

        return repositories.Find(r => r.Id == task.BacklogItem?.RepositoryId) ?? repositories.Find(r => backlog?.RepositoryIds.Contains(r.Id) == true) ?? repositories.FirstOrDefault();
    }

    private async Task<BacklogWork?> BacklogWorkAsync(TaskItem task, Guid runId, CancellationToken cancellationToken)
    {
        if (backlogs is null || task.ProjectId is not { } projectId || (task.BacklogId ?? task.BacklogItem?.BacklogId) is not { } backlogId
            || await backlogs.Projects.GetBacklogAsync(projectId, backlogId, cancellationToken) is not { } backlog)
        {
            return null;
        }

        var briefing = string.Empty;
        IReadOnlyCollection<Guid> scope = task.BacklogItem is null ? task.BacklogItemIds : [task.BacklogItem.Id];
        if (task.BacklogItem is null)
        {
            var items = (await backlogs.Items.ListAsync(backlogId, cancellationToken)).Where(i => scope.Contains(i.Id));
            briefing = BacklogPlan.Describe(items, BacklogWork.TicketWorkflows(await backlogs.Workflows.ListAsync(cancellationToken), projectId));
        }

        return new BacklogWork(runId, backlog, scope, briefing, backlogs, (taskId, token) => this.StartRunAsync(taskId, token));
    }

    private async Task LaunchAsync(RunContext context, Workflow workflow, string title)
    {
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
            workflow, new FlowMessage("task", title));
        context.Handle = handle;

        context.Consuming = true;
        _ = Task.Run(() => this.ConsumeLoopAsync(context), CancellationToken.None);
    }

    // ----------------------------------------------------------------- answer

    public async Task<AgentQuestion> AnswerQuestionAsync(
        Guid runId, Guid questionId, string answer, string? answeredBy = null, Guid? answeredById = null, CancellationToken cancellationToken = default)
    {
        var context = _runs.TryGetValue(runId, out var live)
            ? live
            : throw new InvalidOperationException($"Run '{runId}' is not active.");

        // A resumed run needs a moment to get to its open question again.
        for (var i = 0; i < 100 && context.PendingQuestionId != questionId && context.KnownQuestions.Exists(q => q.Id == questionId); i++)
        {
            await Task.Delay(50, cancellationToken);
        }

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

            // The stored question decides, not the workflow: its choices may
            // be the agent's own (ADR 0029).
            var choices = JsonSerializer.Deserialize<IReadOnlyList<string>>(question.ChoicesJson) ?? [];

            if (choices.Count == 0)
            {
                // Free-text question (ADR 0024): the typed answer, trimmed,
                // non-empty and capped.
                answer = ValidateFreeText(answer);
            }
            else if (choices.Contains(answer, StringComparer.OrdinalIgnoreCase))
            {
                // A declared choice; compare against the declared spelling.
                answer = choices.First(c => string.Equals(c, answer, StringComparison.OrdinalIgnoreCase));
            }
            else if (question.AllowFreeText)
            {
                // Choice question with free-text fallback (ADR 0029): the
                // answer is not a choice, so it is the typed fallback.
                answer = ValidateFreeText(answer);
            }
            else
            {
                throw new InvalidQuestionChoiceException(
                    $"Choice '{answer}' is not allowed; allowed: {string.Join(", ", choices)}.");
            }

            var spec = context.Graph.FindQuestion(question.NodeId)
                ?? throw new InvalidOperationException($"Node '{question.NodeId}' has no question.");
            if (spec.LoopFeedback && string.Equals(answer, spec.LoopChoice, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidQuestionAnswerException("Say what should change; the next round works from your text.");
            }

            var request = context.PendingRequest;
            question.Answer = answer;
            question.AnsweredBy = answeredBy;
            question.AnsweredById = answeredById;
            question.AnsweredAt = DateTimeOffset.UtcNow;
            context.Answered.Add(question);
            context.Dossier.AddAnswer(question.NodeId, question.Prompt, answer);
            NoteApproval(context, question);
            context.PendingQuestionId = null;

            if (context.OpenProposals.Count > 0)
            {
                // The agent asked several questions; it goes on once all are answered.
                await persistence.SaveRunAsync(run, cancellationToken);
                await this.AddEventAsync(
                    context, question.NodeId, RunEventTypes.QuestionAnswered,
                    $"Question '{question.Prompt}' answered{(answeredBy is null ? string.Empty : $" by {answeredBy}")}.");
                await this.RaiseQuestionAsync(context, spec, context.OpenProposals.Dequeue());
                return question;
            }

            var node = run.NodeRuns.FirstOrDefault(n => n.NodeId == question.NodeId);
            node?.State = StateAfterAnswer(spec);
            run.State = RunState.Running;
            context.PendingRequest = null;

            await persistence.SaveRunAsync(run, cancellationToken);
            await this.AddEventAsync(
                context, question.NodeId, RunEventTypes.QuestionAnswered,
                $"Question '{question.Prompt}' answered{(answeredBy is null ? string.Empty : $" by {answeredBy}")}.");

            // Revive the run outside the lock; restart the consume loop if the
            // previous enumeration ended while the question was open.
            var consuming = context.Consuming;
            if (!consuming)
            {
                context.Consuming = true;
                _ = Task.Run(() => this.ConsumeLoopAsync(context), CancellationToken.None);
            }

            await context.Handle!.SendResponseAsync(request.CreateResponse(ReplyOf(context, spec, isAutomatic: false)));

            return question;
        }
        finally
        {
            context.Lock.Release();
        }
    }

    /// <summary>An approval step that a person let pass counts for the stages (ADR 0043).</summary>
    private static void NoteApproval(RunContext context, AgentQuestion question)
    {
        if (question is { AutoAnswered: false, AnsweredById: { } userId }
            && context.Graph.Nodes.FirstOrDefault(n => n.Id == question.NodeId) is { Role: var role }
            && string.Equals(role, "approval", StringComparison.OrdinalIgnoreCase))
        {
            // Sent back, or answered with words of one's own: no approval.
            var approved = string.Equals(question.Answer, "approve", StringComparison.OrdinalIgnoreCase);
            context.Dossier.Approval = approved ? new Stages.StageApproval(userId, question.AnsweredBy ?? userId.ToString()) : null;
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
                await this.OnNodeFailedAsync(context, failed.ExecutorId, this.Describe(context, failed.Data) ?? "unknown failure");
                break;

            case WorkflowErrorEvent error:
                await this.MarkRunFailedAsync(context, this.Describe(context, error.Data) ?? "unknown workflow error");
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
            if (context.TakeReplayed(nodeId, RunEventTypes.NodeStarted))
            {
                return;
            }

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
            if (context.TakeReplayed(nodeId, RunEventTypes.NodeCompleted))
            {
                return;
            }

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
            if (this.stopping)
            {
                return;
            }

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
            context.AskingMessage = request.Request.TryGetDataAs<FlowMessage>(out var message) ? message : null;
            context.PendingRequest = request.Request;
            context.Answered.Clear();
            context.OpenProposals.Clear();
            foreach (var proposal in context.AskingMessage?.Proposals ?? [])
            {
                context.OpenProposals.Enqueue(proposal);
            }

            bool automatic;
            do
            {
                context.OpenProposals.TryDequeue(out var proposal);
                automatic = await this.RaiseQuestionAsync(context, spec, proposal);
            }
            while (automatic && context.OpenProposals.Count > 0);

            if (automatic)
            {
                // Known answers of a resumed run come back here, too; the
                // state of a step that is already further stays.
                var byPerson = context.Answered.Exists(q => !q.AutoAnswered);
                if (!byPerson)
                {
                    RequireNode(context, nodeId).State = StateAfterAnswer(spec);
                }

                context.Run.State = context.KnownQuestions.Exists(q => q.Answer is null) ? context.Run.State : RunState.Running;
                context.PendingRequest = null;
                await persistence.SaveRunAsync(context.Run, context.Cts.Token);
                if (context.Handle is not null)
                {
                    await context.Handle.SendResponseAsync(
                        request.Request.CreateResponse(ReplyOf(context, spec, isAutomatic: !byPerson)));
                }
            }
        }
        finally
        {
            context.Lock.Release();
        }
    }

    /// <summary>
    /// Raises one question: the agent's own (<paramref name="proposal"/>) or
    /// the declared one. Returns true when it was answered automatically.
    /// Holds the context lock (called from the locked handlers).
    /// </summary>
    private async Task<bool> RaiseQuestionAsync(RunContext context, WorkflowGraphQuestion spec, AgentQuestionProposal? proposal)
    {
        var nodeId = spec.NodeId;
        if (context.KnownQuestions.FindIndex(q => q.NodeId == nodeId) is var known and >= 0)
        {
            // Asked before the restart: the person sees it once, and its answer counts.
            var asked = context.KnownQuestions[known];
            context.KnownQuestions = context.KnownQuestions.RemoveAt(known);
            context.PendingQuestionId = asked.Answer is null ? asked.Id : null;
            if (asked.Answer is not null)
            {
                context.Answered.Add(asked);
                context.Dossier.AddAnswer(nodeId, asked.Prompt, asked.AutoAnswered ? $"{asked.Answer} (default, nobody was asked)" : asked.Answer);
                NoteApproval(context, asked);
            }

            return asked.Answer is not null;
        }

        var choices = proposal?.Choices.Select(c => c.Label).ToList() ?? spec.Choices;
        var allowFreeText = spec.AllowFreeText;

        // Only the question's own loop is bounded here. A question that is
        // asked again because a later node looped back (the architect after
        // "revise") must reach the user again.
        var maxLoopsReached = spec is { LoopChoice: not null, ByFindings: false }
            && context.Run.Questions.Count(q => q.NodeId == nodeId) >= spec.MaxLoops;
        if (spec.LoopFeedback)
        {
            // Typed feedback takes the loop (ADR 0031). Once the rounds are
            // used up only the other choices stay; a person still decides.
            choices = [.. choices.Where(c => !string.Equals(c, spec.LoopChoice, StringComparison.OrdinalIgnoreCase))];
            allowFreeText = !maxLoopsReached;
            maxLoopsReached = false;
        }

        var reason = context.AskingMessage?.Reason;
        var question = new AgentQuestion
        {
            RunId = context.Run.Id,
            NodeId = nodeId,
            Prompt = proposal?.Question ?? (reason is null ? spec.Prompt : $"{reason} {spec.Prompt}"),
            ChoicesJson = JsonSerializer.Serialize(choices),
            ChoiceDetailsJson = proposal is null
                ? null
                : JsonSerializer.Serialize(proposal.Choices
                    .Where(c => c.Detail is not null)
                    .ToDictionary(c => c.Label, c => c.Detail)),
            Mode = spec.Mode,
            RecommendedChoice = proposal is null ? spec.RecommendedChoice : proposal.Recommended,
            AllowFreeText = allowFreeText,
        };
        context.Run.Questions.Add(question);
        context.Run.CurrentNodeId = nodeId;

        // Free-text questions (ADR 0024) have no default to answer with, so
        // they always wait for a person.
        if (choices.Count > 0 && (spec.Mode == QuestionMode.Auto || maxLoopsReached))
        {
            question.Answer = proposal is null ? spec.DefaultChoice : proposal.Recommended ?? choices[0];
            question.AnsweredAt = DateTimeOffset.UtcNow;
            question.AutoAnswered = true;
            context.Answered.Add(question);
            context.Dossier.AddAnswer(nodeId, question.Prompt, $"{question.Answer} (default, nobody was asked)");
            context.PendingQuestionId = null;
            var because = spec.Mode == QuestionMode.Auto ? string.Empty : $" (max loops of {spec.MaxLoops} reached, answered with default)";

            await persistence.SaveRunAsync(context.Run, context.Cts.Token);
            await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionRaised,
                $"Question '{question.Prompt}' raised at node '{nodeId}'.");
            await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionAnswered,
                $"Question '{question.Prompt}' auto-answered with '{question.Answer}'{because}.");
            return true;
        }

        RequireNode(context, nodeId).State = NodeRunState.WaitingForUser;
        context.Run.State = spec.Mode == QuestionMode.Pause ? RunState.Paused : RunState.WaitingForUser;
        context.PendingQuestionId = question.Id;

        await persistence.SaveRunAsync(context.Run, context.Cts.Token);
        await this.AddEventAsync(context, nodeId, RunEventTypes.QuestionRaised,
            $"Question '{question.Prompt}' ({spec.Mode}) raised at node '{nodeId}'.");

        if (spec.Mode == QuestionMode.Pause)
        {
            await this.AddEventAsync(context, nodeId, RunEventTypes.RunPaused,
                $"Run parked at node '{nodeId}' (pause mode).");
        }

        return false;
    }

    /// <summary>An agent goes on with the answers to its own questions; every other step is done.</summary>
    private static NodeRunState StateAfterAnswer(WorkflowGraphQuestion spec) =>
        spec.AgentChoices ? NodeRunState.Running : NodeRunState.Completed;

    /// <summary>What goes back into the workflow once every question of the request has its answer.</summary>
    private static QuestionReply ReplyOf(RunContext context, WorkflowGraphQuestion spec, bool isAutomatic)
    {
        var last = context.Answered[^1];
        var answer = spec.AgentChoices
            ? string.Join('\n', context.Answered.Select(q => $"- {q.Prompt} -> {q.Answer}"))
            : last.Answer!;

        // With loop.feedback every typed answer is the feedback (ADR 0031).
        var loops = spec.LoopChoice is not null
            && (string.Equals(last.Answer, spec.LoopChoice, StringComparison.OrdinalIgnoreCase)
                || (spec.LoopFeedback && !spec.Choices.Contains(last.Answer!, StringComparer.OrdinalIgnoreCase)));
        return new QuestionReply(answer, loops, context.AskingMessage?.Content ?? string.Empty, context.AskingMessage?.Input, isAutomatic);
    }

    private async Task OnRunCompletedAsync(RunContext context, WorkflowOutputEvent output)
    {
        await context.Lock.WaitAsync(context.Cts.Token);
        try
        {
            context.Run.State = RunState.Completed;
            context.Run.CompletedAt = DateTimeOffset.UtcNow;
            context.Run.FinalOutput = output.Data is FlowMessage message ? message.Content : output.Data?.ToString();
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
            if (this.stopping || context.Run.State == RunState.Completed)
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

    /// <summary>Validates a typed free-text answer (trimmed, non-empty, capped — ADR 0024/0029).</summary>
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

    /// <summary>The message a person can read; the stack trace goes to the log.</summary>
    private string? Describe(RunContext context, object? failure)
    {
        if (failure is not Exception exception)
        {
            return failure?.ToString();
        }

        logger.LogError(exception, "A step of run {RunId} failed", context.RunId);
        while (exception is System.Reflection.TargetInvocationException or AggregateException && exception.InnerException is { } inner)
        {
            exception = inner;
        }

        return exception.Message;
    }

    private static string QuestionNodeId(string portId) => portId.EndsWith("#q", StringComparison.Ordinal)
        ? portId[..^2]
        : portId;
}
