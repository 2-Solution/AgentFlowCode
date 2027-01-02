namespace AgentFlowCode.Infrastructure.Distribution;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>Configuration section "Runner" (ADR 0060).</summary>
public sealed class RunnerOptions
{
    public const string SectionName = "Runner";

    /// <summary>Address of the API of the control. Set, this program is a runner of its own.</summary>
    public string Control { get; set; } = string.Empty;

    /// <summary>Code from the page Resources; needed once.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = Environment.MachineName;

    /// <summary>What steps may ask for; separated by commas.</summary>
    public string Labels { get; set; } = string.Empty;

    public int Slots { get; set; } = 2;

    /// <summary>Keeps the key of this runner. No agent may read it.</summary>
    public string StateDirectory { get; set; } = string.Empty;

    /// <summary>Lets code and answers go over http to an address that is not a private one.</summary>
    public bool AllowHttp { get; set; }

    /// <summary>A worktree nobody used for so long is removed.</summary>
    public int KeepDays { get; set; } = 7;
}

/// <summary>
/// The runner: asks the control for steps and does them here. It opens the
/// connection, so nothing has to reach this machine.
/// </summary>
public sealed class RunnerService(RunnerOptions options, CodingAgentOptions agents, IAgentProcesses processes, HttpClient http, ILogger<RunnerService> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> active = new();

    private static string Version { get; } = typeof(RunnerService).Assembly.GetName().Version?.ToString(3) ?? "0";

    private string StateFile => Path.Combine(options.StateDirectory, "runner.json");

    private string Repositories => agents.CloneRoot.Length > 0 ? agents.CloneRoot : Path.TrimEndingDirectorySeparator(agents.WorktreeRoot) + "-repositories";

    /// <summary>In a container every program has a system user of its own; on a machine the sandbox does it.</summary>
    private bool Separate => !agents.UseBubblewrap && !OperatingSystem.IsWindows();

    /// <summary>Why this cannot work, or null.</summary>
    public static string? WhyNot(RunnerOptions options, CodingAgentOptions agents) =>
        !Uri.TryCreate(options.Control, UriKind.Absolute, out var control) || control.Scheme is not ("http" or "https") ? "Runner:Control is the address of the API, such as https://agentflow.example:5100."
        : control.Scheme == "http" && !options.AllowHttp && !IsPrivate(control) ? "Code would go over the internet unprotected: use https, or set Runner:AllowHttp when something else protects it."
        : !Path.IsPathFullyQualified(options.StateDirectory) ? "Runner:StateDirectory must be a full path."
        : !Path.IsPathFullyQualified(agents.WorktreeRoot) ? "CodingAgents:WorktreeRoot must be a full path."
        : null;

    private static bool IsPrivate(Uri address) => address.IsLoopback || !address.Host.Contains('.')
        || (IPAddress.TryParse(address.Host, out var ip) && ip.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and < 32, ..] or [100, >= 64 and < 128, ..])
        || address.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || address.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        http.BaseAddress = new Uri(options.Control.TrimEnd('/') + "/");
        http.Timeout = Timeout.InfiniteTimeSpan;
        this.PrepareRoots();
        for (var wait = 2; !stoppingToken.IsCancellationRequested; wait = Math.Min(wait * 2, 60))
        {
            try
            {
                if (http.DefaultRequestHeaders.Authorization is null)
                {
                    await this.SignInAsync(stoppingToken);
                }

                while (true)
                {
                    await this.PollAsync(stoppingToken);
                    wait = 2;
                }
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
            {
                logger.LogError("The control does not accept this runner. Was it removed? Delete {File} and register it with a new code", this.StateFile);
                wait = 60;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or JsonException or TimeoutException)
            {
                logger.LogWarning("The control does not answer ({Reason}); asking again in {Seconds} s", e.Message, wait);
            }

            await Task.Delay(TimeSpan.FromSeconds(wait), stoppingToken);
        }
    }

    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(this.StateFile))
        {
            if (options.Code.Length == 0)
            {
                throw new InvalidOperationException("This runner is not registered. Get a code on the page Resources and set Runner:Code.");
            }

            using var answer = await http.PostAsJsonAsync("api/runner/register", new RunnerRegistration(
                options.Code, options.Name, OperatingSystem.IsWindows() ? "windows" : "linux", Version,
                [.. options.Labels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]), RunnerProtocol.Json, cancellationToken);
            if (answer.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
            {
                throw new InvalidOperationException($"The control refused the registration: {await answer.Content.ReadAsStringAsync(cancellationToken)}");
            }

            var registered = (await answer.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<RunnerRegistered>(RunnerProtocol.Json, cancellationToken))!;
            Directory.CreateDirectory(options.StateDirectory);
            var file = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                file.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using var stream = new FileStream(this.StateFile, file);
            await JsonSerializer.SerializeAsync(stream, registered, RunnerProtocol.Json, cancellationToken);
            logger.LogInformation("Registered as {Name}", registered.Name);
        }

        await using var saved = File.OpenRead(this.StateFile);
        var me = (await JsonSerializer.DeserializeAsync<RunnerRegistered>(saved, RunnerProtocol.Json, cancellationToken))!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", me.Key);
        logger.LogInformation("Runner {Name} works for {Control}", me.Name, http.BaseAddress);
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        var hello = new RunnerHello(
            options.Slots, [.. this.active.Keys], Version,
            [.. agents.Harnesses.Keys.Where(h => processes.WhyUnavailable(h) is null)], await processes.SignInsAsync(cancellationToken));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        List<CloudEvent> events;
        try
        {
            using var answer = await http.PostAsJsonAsync("api/runner/poll", hello, RunnerProtocol.Json, timeout.Token);
            events = (await answer.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<List<CloudEvent>>(RunnerProtocol.Json, timeout.Token))!;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("no answer within a minute");
        }

        foreach (var message in events)
        {
            if (message.Type == RunnerProtocol.StepCancelled)
            {
                if (this.active.TryGetValue(message.Subject, out var running))
                {
                    await running.CancelAsync();
                    await Task.Delay(200, cancellationToken); // Until it has ended, the control says it again.
                }
            }
            else if (message.Type is RunnerProtocol.StepRequested or RunnerProtocol.QuestionAsked)
            {
                var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                this.active[message.Subject] = stop; // Before the next question: the control relies on hearing of it.
                _ = Task.Run(() => this.DoAsync(message, stop), CancellationToken.None);
            }
        }
    }

    private async Task DoAsync(CloudEvent message, CancellationTokenSource stop)
    {
        try
        {
            StepOutcome outcome;
            try
            {
                outcome = message.Type == RunnerProtocol.QuestionAsked
                    ? new StepOutcome(0, string.Empty, string.Empty, null, await this.AnswerAsync(message.Read<AgentQuestion>(), stop.Token))
                    : await this.StepAsync(message.Subject, message.Read<StepOrder>(), stop.Token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                outcome = new StepOutcome(-1, string.Empty, string.Empty, null, e.Message);
            }

            // A result is worth some patience: the work is done.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var content = new StringContent(JsonSerializer.Serialize(CloudEvent.Of("/runner", RunnerProtocol.StepFinished, message.Subject, outcome), RunnerProtocol.Json));
                    content.Headers.ContentType = new MediaTypeHeaderValue(RunnerProtocol.EventType);
                    using var answer = await http.PostAsync("api/runner/events", content, stop.Token);
                    if (answer.IsSuccessStatusCode || answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized)
                    {
                        return;
                    }
                }
                catch (HttpRequestException) when (attempt < 20)
                {
                }

                await Task.Delay(TimeSpan.FromSeconds(3), stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Step {Step} was stopped", message.Subject);
        }
        catch (Exception e)
        {
            logger.LogWarning("The result of step {Step} could not be handed over: {Reason}", message.Subject, e.Message);
        }
        finally
        {
            this.active.TryRemove(message.Subject, out _);
            stop.Dispose();
        }
    }

    private async Task<string?> AnswerAsync(AgentQuestion question, CancellationToken cancellationToken) =>
        processes.WhyUnavailable(question.Harness, question.Connection)
        ?? (question.Connection is { BaseUrl: not null } connection ? await processes.ProbeAsync(connection, cancellationToken) : null);

    private async Task<StepOutcome> StepAsync(Guid id, StepOrder order, CancellationToken cancellationToken)
    {
        if (order.Run.Length is 0 or > 40 || !order.Run.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || !CodeParcel.IsCommit(order.Commit) || !CodeParcel.IsCommit(order.State))
        {
            throw new InvalidOperationException("this is not a step of a run.");
        }

        var (tree, repository) = (Path.Combine(agents.WorktreeRoot, order.Run), Path.Combine(this.Repositories, order.Run + ".git"));
        var git = Path.Combine(repository, "worktrees", order.Run);
        await this.FetchAsync(id, order, tree, repository, git, cancellationToken);

        var result = await processes.RunAsync(
            new AgentRequest(tree, repository, order.Harness, order.Text.Replace(order.Place, tree.Replace('\\', '/'), StringComparison.Ordinal), order.MayWrite, order.MayUseShell, order.Connection) { Keys = order.Keys ?? [], Tools = order.HasTools ? this.ToolsOf(id) : null }, cancellationToken);
        string? state = null;
        if (order.MayWrite)
        {
            state = await CodeParcel.SnapshotAsync(git, tree, cancellationToken);
            if (await TreeAsync(repository, state, cancellationToken) == await TreeAsync(repository, order.State, cancellationToken))
            {
                state = null; // Nothing changed.
            }
            else
            {
                await this.SendAsync(id, repository, state, order.State, cancellationToken);
            }
        }

        return new StepOutcome(result.ExitCode, result.Output, result.Error, state, null);
    }

    /// <summary>The answers come from the control, so its tokens stay there.</summary>
    private ToolAnswer ToolsOf(Guid step) => async (message, cancellationToken) =>
    {
        using var answer = await http.PostAsJsonAsync($"api/runner/steps/{step}/tools", message, RunnerProtocol.Json, cancellationToken);
        return answer.EnsureSuccessStatusCode().StatusCode == HttpStatusCode.NoContent ? null
            : await answer.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonNode>(RunnerProtocol.Json, cancellationToken);
    };

    private static Task<string> TreeAsync(string repository, string commit, CancellationToken cancellationToken) =>
        CodingAgents.GitAsync(repository, cancellationToken, "rev-parse", "--verify", commit + "^{tree}");

    /// <summary>Makes the files here what they are at the control. What is ignored, such as a build, stays.</summary>
    private async Task FetchAsync(Guid id, StepOrder order, string tree, string repository, string git, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(git) && Directory.Exists(repository))
        {
            OwnFiles.DeleteFolder(repository); // Not finished before a restart.
        }

        var isNew = !Directory.Exists(repository);
        if (isNew)
        {
            Directory.CreateDirectory(repository);
            await CodingAgents.GitAsync(repository, cancellationToken, "init", "-q", "--bare");
        }

        var have = isNew ? string.Empty : (await CodingAgents.GitAsync(repository, cancellationToken, "for-each-ref", "--format=%(objectname)", Last)).Trim();
        var file = Path.GetTempFileName();
        try
        {
            using (var answer = await http.GetAsync($"api/runner/steps/{id}/code?have={have}", HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            await using (var target = File.Create(file))
            {
                await answer.EnsureSuccessStatusCode().Content.CopyToAsync(target, cancellationToken);
            }

            await CodeParcel.UnpackAsync(repository, file, order.State, cancellationToken);
        }
        finally
        {
            File.Delete(file);
        }

        await CodingAgents.GitAsync(repository, cancellationToken, "update-ref", Last, order.State);
        if (isNew)
        {
            if (this.Separate)
            {
                await RunGate.OpenAsync(repository, RunGate.ReadGroup(repository), null, cancellationToken);
                Directory.CreateDirectory(tree);
                await RunGate.OpenAsync(tree, RunGate.ReadGroup(tree), RunGate.WriteGroup(tree), cancellationToken);
                await RunGate.OpenAsync(Directory.CreateDirectory(RunGate.Temporary(tree)).FullName, null, RunGate.ReadGroup(tree), cancellationToken);
            }

            await CodingAgents.GitAsync(repository, cancellationToken, "worktree", "add", "-q", "--force", "-B", Branch, tree, order.Commit);
        }

        string[] here = [$"--git-dir={git}", $"--work-tree={tree}"];
        await CodingAgents.GitAsync(tree, cancellationToken, [.. here, "update-ref", "refs/heads/" + Branch, order.Commit]);
        await CodingAgents.GitAsync(tree, cancellationToken, [.. here, "read-tree", "--reset", "-u", order.State]);
        await CodingAgents.GitAsync(tree, cancellationToken, [.. here, "clean", "-fdq"]);
        await CodingAgents.GitAsync(tree, cancellationToken, [.. here, "reset", "-q"]); // An agent sees what is not committed yet.
        Directory.SetLastWriteTimeUtc(repository, DateTime.UtcNow);
    }

    private const string Last = "refs/agentflow-last";
    private const string Branch = "work";

    private async Task SendAsync(Guid id, string repository, string state, string known, CancellationToken cancellationToken)
    {
        var file = Path.Combine(Path.GetTempPath(), $"afc-parcel-{Guid.NewGuid():N}");
        try
        {
            await CodeParcel.PackAsync(repository, state, [known], file, cancellationToken);
            await using var stream = File.OpenRead(file);
            using var answer = await http.PutAsync($"api/runner/steps/{id}/code", new StreamContent(stream), cancellationToken);
            answer.EnsureSuccessStatusCode();
        }
        finally
        {
            File.Delete(file);
        }
    }

    private void PrepareRoots()
    {
        foreach (var root in (string[])[agents.WorktreeRoot, this.Repositories])
        {
            Directory.CreateDirectory(root);
            if (this.Separate)
            {
                RunGate.Close(root);
            }
        }

        foreach (var repository in Directory.GetDirectories(this.Repositories, "*.git").Where(d => Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-options.KeepDays)))
        {
            var tree = Path.Combine(agents.WorktreeRoot, Path.GetFileNameWithoutExtension(repository));
            foreach (var old in (string[])[tree, RunGate.Temporary(tree), repository])
            {
                try
                {
                    OwnFiles.DeleteFolder(old);
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning("{Directory} could not be removed: {Reason}", old, e.Message);
                }
            }
        }
    }
}
