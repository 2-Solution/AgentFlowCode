namespace AgentFlowCode.Infrastructure.Distribution;

using System.Collections.Concurrent;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using AgentQuestion = AgentFlowCode.Infrastructure.Agents.AgentQuestion;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>A runner as it is now.</summary>
public sealed record RunnerState(bool IsConnected, int Steps, RunnerHello? Hello);

/// <param name="Run">How the worktree of the run is called: the start of its id.</param>
/// <param name="Runner">Who does it; empty for the built-in one, null while nobody can.</param>
/// <param name="Waits">Why it does not run yet, or null when it does.</param>
public sealed record StepAtWork(string Run, Guid? Runner, DateTimeOffset Since, string? Waits, IReadOnlyList<string> Needs);

/// <summary>
/// Finds the runner for a step (ADR 0060). The control knows nothing but
/// <see cref="IAgentProcesses"/>; who does the step, and where, is decided here.
/// The files stay with the control: a runner gets them as they are, and only what a
/// finished step changed comes back. So a runner that is lost costs the step, not the run.
/// </summary>
public sealed class Distributor(IOptions<CodingAgentOptions> options, IRunnerStore store, ILogger<Distributor> logger) : IAgentProcesses, IDisposable
{
    /// <summary>The runner next to the control does this many at once before others are preferred.</summary>
    private const int BuiltInSlots = 4;

    private readonly IAgentProcesses builtIn = LocalAgentProcesses.BuiltIn(options.Value);
    private readonly ConcurrentDictionary<Guid, Session> sessions = new();
    private readonly ConcurrentDictionary<string, Guid> places = new();
    private readonly ConcurrentDictionary<Guid, StepAtWork> work = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> freeSince = new();
    private int builtInSteps;

    /// <summary>A runner asks at least this often.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(25);

    /// <summary>After this silence its steps go to another one.</summary>
    public TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>How often a step that waits looks for a runner.</summary>
    public TimeSpan Look { get; init; } = TimeSpan.FromSeconds(2);

    private IEnumerable<Session> Connected => this.sessions.Values.Where(s => !s.Runner.IsPaused && DateTime.UtcNow - s.Seen < this.Silence);

    public RunnerState StateOf(Guid runner) => this.sessions.TryGetValue(runner, out var session)
        ? new RunnerState(DateTime.UtcNow - session.Seen < this.Silence, session.Orders.Count, session.Hello) : new RunnerState(false, 0, null);

    /// <summary>Every step that runs or waits now.</summary>
    public IReadOnlyList<StepAtWork> Work => [.. this.work.Values.OrderBy(w => w.Since)];

    /// <summary>Whether a step waits that a runner with these labels could do.</summary>
    public bool IsMissed(IEnumerable<string> labels) => this.work.Values.Any(w => w.Runner is null && w.Needs.All(n => labels.Contains(n, StringComparer.OrdinalIgnoreCase)));

    /// <summary>Since when a runner has nothing to do; unknown before its first step after a start.</summary>
    public DateTimeOffset? FreeSince(Guid runner) => this.freeSince.TryGetValue(runner, out var since) ? since : null;

    /// <summary>False where only runners that registered do the work.</summary>
    public bool HasBuiltIn => options.Value.BuiltIn;

    /// <summary>Why the built-in runner does nothing, or null.</summary>
    public string? WhyNotBuiltIn => this.builtIn.WhyUnavailable(null);

    // ------------------------------------------------------------ towards the control

    public string? WhyUnavailable(string? harness, AgentConnection? connection = null) =>
        this.builtIn.WhyUnavailable(harness, connection) is not { } reason || this.Connected.Any(s => Can(s, harness, connection)) ? null : reason;

    public async Task<string?> ProbeAsync(AgentConnection connection, CancellationToken cancellationToken)
    {
        var reason = await this.builtIn.ProbeAsync(connection, cancellationToken);
        foreach (var session in reason is null ? [] : this.Connected.ToList())
        {
            if (await this.AskAsync(session, new AgentQuestion(null, connection), cancellationToken) is null)
            {
                return null;
            }
        }

        return reason;
    }

    public async Task<Dictionary<string, List<string>>> SignInsAsync(CancellationToken cancellationToken)
    {
        var all = new Dictionary<string, List<string>>(await this.builtIn.SignInsAsync(cancellationToken), StringComparer.OrdinalIgnoreCase);
        foreach (var (harness, ways) in this.Connected.SelectMany(s => s.Hello.SignIns))
        {
            all[harness] = [.. (all.GetValueOrDefault(harness) ?? []).Union(ways)];
        }

        return all;
    }

    public async Task<ProcessResult> RunAsync(AgentRequest request, CancellationToken cancellationToken)
    {
        var run = Path.GetFileName(Path.TrimEndingDirectorySeparator(request.Worktree));
        var lost = new HashSet<Guid>();
        var id = Guid.NewGuid();
        try
        {
            while (true)
            {
                var session = await this.ChooseAsync(id, request, run, lost, cancellationToken);
                var runner = session?.Runner.Id ?? Guid.Empty;
                this.places[run] = runner;
                this.work[id] = new StepAtWork(run, runner, DateTimeOffset.UtcNow, session is null ? null : Queued(session), request.Needs);
                try
                {
                    if (session is not null)
                    {
                        return await this.RunThereAsync(id, session, request, run, cancellationToken);
                    }

                    Interlocked.Increment(ref this.builtInSteps);
                    try
                    {
                        return await this.builtIn.RunAsync(request, cancellationToken);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref this.builtInSteps);
                    }
                }
                catch (RunnerLostException) when (request.Once)
                {
                    throw new InvalidOperationException($"The connection to the runner {session!.Runner.Name} was lost. Look whether the command was done before you start it again.");
                }
                catch (RunnerLostException)
                {
                    logger.LogWarning("Runner {Runner} is gone; its step starts again elsewhere", session!.Runner.Name);
                    lost.Add(session.Runner.Id);
                }
                finally
                {
                    this.freeSince[runner] = DateTimeOffset.UtcNow;
                }
            }
        }
        finally
        {
            this.work.TryRemove(id, out _);
        }
    }

    private static string Queued(Session session) => $"{session.Runner.Name} has no free place";

    /// <summary>
    /// Waits for a runner with the labels the step needs: a machine that is switched on
    /// later takes it then. Everything else that is missing is a mistake and ends the step.
    /// </summary>
    private async Task<Session?> ChooseAsync(Guid id, AgentRequest request, string run, HashSet<Guid> lost, CancellationToken cancellationToken)
    {
        while (request.Needs.Any(n => !n.Equals("linux", StringComparison.OrdinalIgnoreCase)) && !this.Connected.Any(s => HasLabels(s, request.Needs)))
        {
            var reason = $"no connected runner has: {string.Join(", ", request.Needs)}";
            if (!this.work.TryGetValue(id, out var known) || known.Waits != reason)
            {
                this.work[id] = new StepAtWork(run, null, DateTimeOffset.UtcNow, reason, request.Needs);
                logger.LogInformation("A step of run {Run} waits: {Reason}", run, reason);
            }

            await Task.Delay(this.Look, cancellationToken);
            lost.Clear(); // Who comes back may take it again.
        }

        return await this.ChooseAsync(request, run, lost, cancellationToken);
    }

    private static bool HasLabels(Session session, IReadOnlyList<string> needs) => needs.All(n => Labels(session.Runner).Contains(n, StringComparer.OrdinalIgnoreCase));

    /// <returns>Null for the built-in one.</returns>
    private async Task<Session?> ChooseAsync(AgentRequest request, string run, HashSet<Guid> lost, CancellationToken cancellationToken)
    {
        var needs = request.Needs;
        var reason = needs.Any(n => !n.Equals("linux", StringComparison.OrdinalIgnoreCase))
            ? $"no connected runner has what the step needs: {string.Join(", ", needs)}." : this.builtIn.WhyUnavailable(request.Harness, request.Connection);
        var last = this.places.TryGetValue(run, out var place) ? place : (Guid?)null;
        var found = new List<(Session? Runner, double Load)>();
        if (reason is null)
        {
            found.Add((null, (double)Volatile.Read(ref this.builtInSteps) / BuiltInSlots));
        }

        foreach (var session in this.Connected.Where(s => !lost.Contains(s.Runner.Id)
            && HasLabels(s, needs) && Can(s, request.Harness, request.Connection)).ToList())
        {
            // Whether it reaches the server of the model, only the runner itself knows.
            if (request.Connection is not { By: AccessBy.Endpoint } || await this.AskAsync(session, new AgentQuestion(request.Harness, request.Connection), cancellationToken) is null)
            {
                found.Add((session, (double)session.Orders.Count / Math.Max(1, session.Hello.Slots)));
            }
        }

        return found.Count == 0 ? throw new InvalidOperationException($"Nobody can do this step: {reason}")
            // A run stays where it is: what it built lies there.
            : found.OrderByDescending(f => (f.Runner?.Runner.Id ?? Guid.Empty) == last).ThenBy(f => f.Load).First().Runner;
    }

    public static IEnumerable<string> Labels(Runner runner) => runner.Labels.Prepend(runner.System);

    private static bool Can(Session session, string? harness, AgentConnection? connection) =>
        harness is null || (session.Hello.Programs.Contains(harness, StringComparer.OrdinalIgnoreCase) && connection?.By switch
        {
            AccessBy.Endpoint => true,
            AccessBy.ApiKey => Ways(session, harness).Contains("API key"),
            AccessBy.Subscription => Ways(session, harness).Contains("subscription"),
            _ => Ways(session, harness).Count > 0,
        });

    private static List<string> Ways(Session session, string harness) =>
        session.Hello.SignIns.FirstOrDefault(w => w.Key.Equals(harness, StringComparison.OrdinalIgnoreCase)).Value ?? [];

    private async Task<ProcessResult> RunThereAsync(Guid id, Session session, AgentRequest request, string run, CancellationToken cancellationToken)
    {
        var git = Path.Combine(request.GitDirectory, "worktrees", run);
        var state = await CodeParcel.SnapshotAsync(git, request.Worktree, cancellationToken);
        var commit = (await CodingAgents.GitAsync(request.Worktree, cancellationToken, $"--git-dir={git}", "rev-parse", "HEAD")).Trim();
        var order = new Order(request.GitDirectory, state, CloudEvent.Of("/distributor", RunnerProtocol.StepRequested, Guid.NewGuid(), new StepOrder(
            run, commit, state, Path.TrimEndingDirectorySeparator(request.Worktree), request.Harness, request.Text, request.MayWrite, request.MayUseShell, request.Connection, request.Keys, request.Tools is not null)))
        {
            Tools = request.Tools,
            OnGiven = () => this.work[id] = new StepAtWork(run, session.Runner.Id, DateTimeOffset.UtcNow, null, request.Needs),
        };
        try
        {
            var outcome = await this.SendAsync(session, order, cancellationToken);
            if (outcome.Refusal is not null)
            {
                throw new InvalidOperationException($"Runner '{session.Runner.Name}' refused: {outcome.Refusal}");
            }

            // What a step changed that only reads is left behind there.
            if (request.MayWrite && outcome.State is not null)
            {
                if (order.Parcel is null)
                {
                    throw new InvalidOperationException($"Runner '{session.Runner.Name}' did not send the files of the step.");
                }

                await CodeParcel.UnpackAsync(request.GitDirectory, order.Parcel, outcome.State, cancellationToken);
                await CodeParcel.MoveAsync(git, request.Worktree, state, outcome.State, cancellationToken);
            }

            return new ProcessResult(outcome.ExitCode, outcome.Output, outcome.Error);
        }
        finally
        {
            if (order.Parcel is not null)
            {
                File.Delete(order.Parcel);
            }
        }
    }

    private async Task<StepOutcome> SendAsync(Session session, Order order, CancellationToken cancellationToken)
    {
        session.Orders[order.Event.Subject] = order;
        session.Signal();
        try
        {
            while (await Task.WhenAny(order.Outcome.Task, Task.Delay(this.Silence / 10, cancellationToken)) != order.Outcome.Task)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (DateTime.UtcNow - session.Seen > this.Silence)
                {
                    throw new RunnerLostException();
                }
            }

            return await order.Outcome.Task;
        }
        finally
        {
            session.Orders.TryRemove(order.Event.Subject, out _); // The runner stops what is not in here.
            session.Signal();
        }
    }

    /// <summary>Null when the runner can do it. Kept for a moment: a step would ask twice.</summary>
    private async Task<string?> AskAsync(Session session, AgentQuestion question, CancellationToken cancellationToken)
    {
        if (session.Answers.TryGetValue(question, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(1))
        {
            return known.Reason;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        string? reason;
        try
        {
            var answer = await this.SendAsync(session, new Order(null, null, CloudEvent.Of("/distributor", RunnerProtocol.QuestionAsked, Guid.NewGuid(), question)), timeout.Token);
            reason = answer.Refusal;
        }
        catch (Exception e) when (e is RunnerLostException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return "it does not answer.";
        }

        session.Answers[question] = (DateTime.UtcNow, reason);
        return reason;
    }

    // ------------------------------------------------------------ towards the runners

    /// <summary>A runner asks for work. Waits until there is some, or until it should say again that it is there.</summary>
    public async Task<IReadOnlyList<CloudEvent>> PollAsync(Runner runner, RunnerHello hello, CancellationToken cancellationToken)
    {
        var session = this.sessions.GetOrAdd(runner.Id, _ => new Session { Runner = runner, Hello = hello });
        (session.Runner, session.Hello, session.Seen) = (runner, hello, DateTime.UtcNow);
        foreach (var (id, order) in session.Orders)
        {
            if (hello.Active.Contains(id))
            {
                order.Arrived = true;
            }
            else if (order.Arrived)
            {
                order.Outcome.TrySetException(new RunnerLostException()); // It was started anew meanwhile.
            }
            else
            {
                order.Given = false; // The answer with it got lost on the way.
            }
        }

        if (DateTime.UtcNow - session.Saved > TimeSpan.FromMinutes(1))
        {
            session.Saved = DateTime.UtcNow;
            await store.SeenAsync(runner.Id, hello.Version, cancellationToken);
        }

        for (var until = DateTime.UtcNow + this.Patience; ; await session.WaitAsync(until - DateTime.UtcNow, cancellationToken))
        {
            session.Seen = DateTime.UtcNow;
            List<CloudEvent> events = [.. hello.Active.Where(id => !session.Orders.ContainsKey(id)).Select(id => CloudEvent.Of("/distributor", RunnerProtocol.StepCancelled, id))];
            lock (session)
            {
                var free = hello.Slots - session.Orders.Values.Count(o => o is { Given: true, State: not null });
                foreach (var order in session.Orders.Values.Where(o => !o.Given).OrderBy(o => o.Event.Time))
                {
                    if (order.State is null || (free-- > 0 && !runner.IsPaused))
                    {
                        order.Given = true;
                        order.OnGiven?.Invoke();
                        events.Add(order.Event);
                    }
                }
            }

            if (events.Count > 0 || DateTime.UtcNow >= until)
            {
                return events;
            }
        }
    }

    /// <summary>Writes the code of a step into a file. Null when this runner does not have that step.</summary>
    public async Task<string?> PackAsync(Guid runner, Guid step, IEnumerable<string> have, CancellationToken cancellationToken)
    {
        if (this.OrderOf(runner, step) is not { Repository: { } repository, State: { } state })
        {
            return null;
        }

        var file = Path.Combine(Path.GetTempPath(), $"afc-parcel-{Guid.NewGuid():N}");
        await CodeParcel.PackAsync(repository, state, have, file, cancellationToken);
        return file;
    }

    /// <summary>Takes the files of a step; they are used only when the step ends well.</summary>
    public async Task<bool> TakeAsync(Guid runner, Guid step, Stream parcel, CancellationToken cancellationToken)
    {
        if (this.OrderOf(runner, step) is not { State: not null } order)
        {
            return false;
        }

        var path = Path.Combine(Path.GetTempPath(), $"afc-parcel-{step:N}");
        await using var file = File.Create(path);
        order.Parcel = path;
        await parcel.CopyToAsync(file, cancellationToken);
        return true;
    }

    /// <summary>An agent of this step asks its tools. False when this runner does not have that step, or the step has none.</summary>
    public async Task<(bool Found, System.Text.Json.Nodes.JsonNode? Answer)> AskToolsAsync(Guid runner, Guid step, System.Text.Json.Nodes.JsonNode message, CancellationToken cancellationToken) =>
        this.OrderOf(runner, step) is { Tools: { } tools, Given: true } ? (true, await tools(message, cancellationToken)) : (false, null);

    public bool Finish(Guid runner, Guid step, StepOutcome outcome) => this.OrderOf(runner, step)?.Outcome.TrySetResult(outcome) == true;

    /// <summary>It was removed or paused, or has another name.</summary>
    public void Changed(Runner runner, bool isGone)
    {
        if (!this.sessions.TryGetValue(runner.Id, out var session))
        {
            return;
        }

        session.Runner = runner;
        if (isGone && this.sessions.TryRemove(runner.Id, out _))
        {
            foreach (var order in session.Orders.Values)
            {
                order.Outcome.TrySetException(new RunnerLostException());
            }
        }

        session.Signal();
    }

    public void Dispose() => (this.builtIn as IDisposable)?.Dispose();

    private Order? OrderOf(Guid runner, Guid step) =>
        this.sessions.TryGetValue(runner, out var session) && session.Orders.TryGetValue(step, out var order) ? order : null;

    private sealed class RunnerLostException : Exception;

    private sealed class Order(string? repository, string? state, CloudEvent @event)
    {
        public string? Repository => repository;

        /// <summary>Null for a question.</summary>
        public string? State => state;

        public CloudEvent Event => @event;

        public TaskCompletionSource<StepOutcome> Outcome { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Given { get; set; }

        public Action? OnGiven { get; init; }

        public ToolAnswer? Tools { get; init; }

        /// <summary>The runner has named it itself.</summary>
        public bool Arrived { get; set; }

        public string? Parcel { get; set; }
    }

    private sealed class Session
    {
        private readonly SemaphoreSlim signal = new(0);

        public required Runner Runner { get; set; }

        public required RunnerHello Hello { get; set; }

        public DateTime Seen { get; set; }

        public DateTime Saved { get; set; }

        public ConcurrentDictionary<Guid, Order> Orders { get; } = new();

        public ConcurrentDictionary<AgentQuestion, (DateTime At, string? Reason)> Answers { get; } = new();

        public void Signal() => this.signal.Release();

        public Task WaitAsync(TimeSpan time, CancellationToken cancellationToken) =>
            time > TimeSpan.Zero ? this.signal.WaitAsync(time, cancellationToken) : Task.CompletedTask;
    }
}
