namespace AgentFlowCode.Infrastructure.Agents;

using System.Runtime.InteropServices;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

/// <summary>A program to run in a worktree: a coding agent, or a command of a check step.</summary>
/// <param name="Worktree">Directory of the run.</param>
/// <param name="GitDirectory">Git directory of the repository, readable for the program.</param>
/// <param name="Harness">The coding agent; null for a command.</param>
/// <param name="Text">The briefing of the agent, or the command line for the shell.</param>
public sealed record AgentRequest(string Worktree, string GitDirectory, string? Harness, string Text, bool MayWrite, bool MayUseShell, AgentConnection? Connection = null)
{
    /// <summary>Labels the runner must have.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>NAMES of variables an own step asks for (ADR 0066).</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>Not started again when its runner is lost: it may have been done already.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Once { get; init; }

    /// <summary>Answers the tools of the step (ADR 0067); stays in this process.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ToolAnswer? Tools { get; init; }

    /// <summary>Set for another process: it asks with this for the answers.</summary>
    public Guid? ToolsId { get; init; }
}

/// <summary>The access a person chose (ADR 0053); null leaves it to the settings of the server.</summary>
/// <param name="BaseUrl">Address of the endpoint, for <see cref="AccessBy.Endpoint"/>.</param>
/// <param name="KeyVariable">NAME of the variable with its key.</param>
public sealed record AgentConnection(AccessBy By, string? Model, string? BaseUrl, string? KeyVariable);

public sealed record AgentQuestion(string? Harness, AgentConnection? Connection);

public sealed record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>Where the programs run: on this machine, or in the container of the agents (ADR 0038).</summary>
public interface IAgentProcesses
{
    string? WhyUnavailable(string? harness, AgentConnection? connection = null);

    /// <summary>How each agent is signed in; one that is not is missing.</summary>
    /// <summary>Null when the agents reach the endpoint, which the API may do where they may not.</summary>
    Task<string?> ProbeAsync(AgentConnection connection, CancellationToken cancellationToken);

    /// <summary>Every access that is there, per agent.</summary>
    Task<Dictionary<string, List<string>>> SignInsAsync(CancellationToken cancellationToken);

    Task<ProcessResult> RunAsync(AgentRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Runs the programs here, each in bubblewrap or, inside the container of the
/// agents, as a system user of its own.
/// </summary>
public sealed partial class LocalAgentProcesses(CodingAgentOptions options) : IAgentProcesses, IDisposable
{
    private const int NoGroup = 65534;

    private readonly AgentSweep sweep = new(options);

    public void Dispose() => this.sweep.Dispose();

    /// <summary>The runner that came with the control: the container next to it, or this process.</summary>
    public static IAgentProcesses BuiltIn(CodingAgentOptions options) =>
        !options.BuiltIn ? new NoAgentProcesses() : options.Socket.Length > 0 ? new RemoteAgentProcesses(options.Socket) : new LocalAgentProcesses(options);

    /// <summary>Everything else of our environment, such as connection strings, stays out.</summary>
    internal static readonly string[] BasicEnvironment =
    [
        "PATH", "HOME", "USER", "LANG", "LC_ALL", "TERM", "TMPDIR", "XDG_RUNTIME_DIR",
        "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY", "PLAYWRIGHT_BROWSERS_PATH", "http_proxy", "https_proxy", "no_proxy", "NODE_USE_ENV_PROXY",
        // Without these no program starts on Windows; other systems do not have them.
        "SystemRoot", "SystemDrive", "ComSpec", "PATHEXT", "TEMP", "TMP", "USERPROFILE", "APPDATA", "LOCALAPPDATA",
        "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS",
    ];

    public string? WhyUnavailable(string? harness, AgentConnection? connection = null) =>
        OperatingSystem.IsWindows() ? this.WhyUnavailableOnWindows(harness, connection)
        : !Path.IsPathFullyQualified(options.HomeRoot) ? "CodingAgents:HomeRoot must be a full path."
        : options.UseBubblewrap && !File.Exists(Bubblewrap.Program) ? "the sandbox program bubblewrap is not installed."
        : !options.UseBubblewrap && options.CheckUserId is null ? "without bubblewrap CodingAgents:CheckUserId must name a system user."
        : harness is null ? null
        : !options.Harnesses.TryGetValue(harness, out var entry) || entry.Command.Length == 0 ? $"CodingAgents:Harnesses:{harness}:Command is not set."
        : !File.Exists(entry.Command) ? $"the program '{entry.Command}' does not exist."
        : !options.UseBubblewrap && entry.UserId is null ? $"CodingAgents:Harnesses:{harness}:UserId is not set."
        : WhyNoEndpoint(harness, connection) is { } missing ? missing
        : harness.Equals(CodingHarness.Gemini, StringComparison.OrdinalIgnoreCase) ? GeminiCommand.WhyUnavailable(contained: !options.UseBubblewrap)
        : harness.Equals(CodingHarness.OpenCode, StringComparison.OrdinalIgnoreCase) ? OpenCodeCommand.WhyUnavailable(With(entry, connection))
        : null;

    /// <summary>The steps are written for a shell; git brings one along.</summary>
    internal static string WindowsShell { get; } = new[] { "ProgramW6432", "ProgramFiles" }
        .Select(v => Path.Combine(Environment.GetEnvironmentVariable(v) ?? @"C:\Program Files", "Git", "bin", "bash.exe")).FirstOrDefault(File.Exists) ?? string.Empty;

    private string? WhyUnavailableOnWindows(string? harness, AgentConnection? connection) =>
        WindowsShell.Length == 0 ? "Git for Windows is not installed."
        : harness is null ? null
        : !options.Harnesses.TryGetValue(harness, out var entry) || entry.Command.Length == 0 ? $"CodingAgents:Harnesses:{harness}:Command is not set."
        : !File.Exists(entry.Command) || !entry.Command.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? $"'{entry.Command}' is not an .exe file."
        : harness.Equals(CodingHarness.Gemini, StringComparison.OrdinalIgnoreCase) || harness.Equals(CodingHarness.OpenCode, StringComparison.OrdinalIgnoreCase) ? "it is kept in its bounds on Linux only."
        : WhyNoEndpoint(harness, connection);

    private static string? WhyNoEndpoint(string harness, AgentConnection? connection) =>
        connection is not { By: AccessBy.Endpoint } ? null
        : string.IsNullOrWhiteSpace(connection.BaseUrl) ? "its endpoint was removed: choose another one on the page AI."
        : string.IsNullOrWhiteSpace(connection.Model) ? "no model is chosen for its endpoint."
        : !string.IsNullOrWhiteSpace(connection.KeyVariable) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(connection.KeyVariable))
            ? $"the variable {connection.KeyVariable} with the key of the endpoint is not set where the agents run."
        : null;

    /// <summary>What was chosen on the page goes before the settings of the server.</summary>
    internal static HarnessOptions With(HarnessOptions entry, AgentConnection? connection) => connection is null ? entry : new()
    {
        Command = entry.Command,
        UserId = entry.UserId,
        KeyVariables = entry.KeyVariables,
        Model = string.IsNullOrWhiteSpace(connection.Model) ? entry.Model : connection.Model,
        BaseUrl = connection.By == AccessBy.Endpoint ? connection.BaseUrl?.Trim().TrimEnd('/') : null,
        BaseUrlKeyVariable = connection.By == AccessBy.Endpoint ? connection.KeyVariable : null,
        Arguments = connection.By == AccessBy.Endpoint ? [] : entry.Arguments,
        // The key of a provider never goes to an endpoint of somebody else.
        PassEnvironment = connection.By switch
        {
            AccessBy.Endpoint => [],
            AccessBy.Subscription => [.. entry.PassEnvironment.Except(entry.KeyVariables)],
            _ => entry.PassEnvironment,
        },
    };

    /// <summary>Said when the list of hosts is the reason; the page offers the entry then (ADR 0072).</summary>
    public const string ProxyRefuses = "the proxy of the agents does not let them reach ";

    private static string Refused(string address) => $"{ProxyRefuses}{new Uri(address).Authority}.";

    public async Task<string?> ProbeAsync(AgentConnection connection, CancellationToken cancellationToken)
    {
        // Through the same proxy as the agents.
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using var answer = await http.GetAsync($"{connection.BaseUrl!.Trim().TrimEnd('/')}/models", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return answer.Headers.Contains("X-Squid-Error") ? Refused(connection.BaseUrl) : null;
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ProxyTunnelError && e.Message.Contains("403", StringComparison.Ordinal))
        {
            return Refused(connection.BaseUrl!);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return $"the agents do not reach {new Uri(connection.BaseUrl!).Authority}.";
        }
    }

    public async Task<Dictionary<string, List<string>>> SignInsAsync(CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string way)
        {
            found.TryAdd(name, []);
            found[name].Add(way);
        }

        if (File.Exists(options.LoginProgram))
        {
            var (_, output, _) = await ProcessRunner.RunAsync(options.LoginProgram, ["status"], "/", null, BasicEnvironment, cancellationToken);
            foreach (var line in output.Split('\n').Where(l => l.EndsWith(": signed in", StringComparison.Ordinal)))
            {
                Add(line[..line.IndexOf(':')], "subscription");
            }
        }

        foreach (var (name, harness) in options.Harnesses.Where(h => h.Value.KeyVariables.Any(v => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v)))))
        {
            Add(name, "API key");
        }

        foreach (var (name, _) in options.Harnesses.Where(h => !string.IsNullOrWhiteSpace(h.Value.BaseUrl)))
        {
            Add(name, "own server");
        }

        return found;
    }

    public async Task<ProcessResult> RunAsync(AgentRequest request, CancellationToken cancellationToken)
    {
        if (this.WhyUnavailable(request.Harness, request.Connection) is { } reason)
        {
            throw new InvalidOperationException($"'{request.Harness ?? "checks"}' cannot run: {reason}");
        }

        if (request.Keys.Count == 0)
        {
            await using var gateway = request.Tools is null || request.Harness is null ? null : ToolGateway.Start(request.Tools);
            return await this.StartAsync(request, gateway, cancellationToken);
        }

        // Checked where the variables are: whatever asks, it gets none that is not meant for steps.
        var values = request.Keys.Select(k => StepDefinition.KeyName.IsMatch(k) && request.Harness is null && Environment.GetEnvironmentVariable(k) is { Length: > 0 } value
            ? value : throw new InvalidOperationException($"the variable {k} is not set where the step runs.")).ToList();
        var result = await this.StartAsync(request, null, cancellationToken);
        string Hide(string text) => values.Aggregate(text, (t, v) => t.Replace(v, "***", StringComparison.Ordinal));
        return result with { Output = Hide(result.Output), Error = Hide(result.Error) };
    }

    private Task<ProcessResult> StartAsync(AgentRequest request, ToolGateway? gateway, CancellationToken cancellationToken) =>
        options.UseBubblewrap || OperatingSystem.IsWindows() ? this.DoAsync(request, gateway, cancellationToken)
        : this.sweep.DuringAsync(() => this.DoAsync(request, gateway, cancellationToken), cancellationToken);

    private async Task<ProcessResult> DoAsync(AgentRequest request, ToolGateway? gateway, CancellationToken cancellationToken)
    {
        var harness = request.Harness is null ? null : With(options.Harnesses[request.Harness], request.Connection);
        var command = harness is null
            ? new HarnessCommand(["-c", request.Text], null, output => output)
            : HarnessCommand.For(
                new CodingStep(request.Harness!, new RunWorktree(request.Worktree, string.Empty, string.Empty, string.Empty), request.Text, request.MayWrite, request.MayUseShell),
                harness.Model, contained: !options.UseBubblewrap, harness.Arguments,
                string.IsNullOrWhiteSpace(harness.BaseUrl) ? null : new OwnServer(harness.BaseUrl, harness.BaseUrlKeyVariable), gateway?.Url);
        var program = harness?.Command ?? "/bin/sh";
        string[] environment = [.. BasicEnvironment, .. request.Keys, .. harness?.PassEnvironment ?? [],
            .. string.IsNullOrWhiteSpace(harness?.BaseUrl) || string.IsNullOrWhiteSpace(harness.BaseUrlKeyVariable) ? Array.Empty<string>() : [harness.BaseUrlKeyVariable]];
        var secrets = command.Secrets.ToDictionary(
            s => s.Key, s => s.Value is { Length: > 0 } source && Environment.GetEnvironmentVariable(source) is { Length: > 0 } value ? value : "none");
        var settings = new Dictionary<string, string>(command.Environment.Concat(secrets));
        if (gateway is not null)
        {
            settings[ToolGateway.KeyVariable] = gateway.Key;
            settings["NO_PROXY"] = settings["no_proxy"] = string.Join(',', new[] { Environment.GetEnvironmentVariable("NO_PROXY"), "localhost,127.0.0.1" }.Where(v => !string.IsNullOrEmpty(v)));
        }

        var home = Path.Combine(options.HomeRoot, request.Harness?.ToLowerInvariant() ?? "checks");

        if (OperatingSystem.IsWindows())
        {
            // No sandbox: the machine itself is the boundary (ADR 0060).
            return await ProcessRunner.RunAsync(
                harness is null ? WindowsShell : program, harness is null ? ["-l", "-c", "cd \"$0\" && eval \"$1\"", request.Worktree, request.Text] : command.Arguments,
                request.Worktree, command.StandardInput, environment, cancellationToken, settings);
        }

        if (!options.UseBubblewrap)
        {
            var prefix = Identity(request, harness?.UserId ?? options.CheckUserId!.Value, options.WriteGroupId);
            string[] confine = File.Exists(options.ConfineProgram) ? [options.ConfineProgram] : [];
            var variables = new Dictionary<string, string>(settings) { ["HOME"] = home, ["GIT_OPTIONAL_LOCKS"] = "0" };
            var temporary = RunGate.Temporary(request.Worktree);
            if (Directory.Exists(temporary))
            {
                variables["TMPDIR"] = variables["CLAUDE_CODE_TMPDIR"] = temporary;
            }

            try
            {
                // We cannot enter the worktree ourselves, so the program changes into it.
                return await ProcessRunner.RunAsync(
                    "/usr/bin/setsid", [.. prefix, "/usr/bin/env", "-C", request.Worktree, .. confine, program, .. command.Arguments],
                    "/", command.StandardInput, environment, cancellationToken, variables, killGroup: true);
            }
            finally
            {
                if (variables.ContainsKey("TMPDIR"))
                {
                    // Only the user of the program can remove what it made.
                    await ProcessRunner.RunAsync(
                        "/usr/bin/setsid", [.. prefix, "/usr/bin/find", temporary, "-mindepth", "1", "-delete"], "/", null, [], CancellationToken.None);
                }
            }
        }

        if (harness is not null)
        {
            Directory.CreateDirectory(home, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var wrapped = Bubblewrap.Wrap(
            program, command.Arguments, request.Worktree, request.MayWrite, request.GitDirectory, harness is null ? null : home,
            [.. options.ReadOnlyPaths, .. ProgramDirectory(program)]);
        return await ProcessRunner.RunAsync(Bubblewrap.Program, wrapped, request.Worktree, command.StandardInput, environment, cancellationToken, settings);
    }

    /// <summary>
    /// The system user keeps the agents apart, the groups the runs (ADR 0050).
    /// The main group differs per worktree, so the kernel also refuses /proc
    /// of a program of another run with the same user. A step that only reads
    /// gets none of the groups that may write.
    /// </summary>
    internal static string[] Identity(AgentRequest request, int user, int? writeGroup)
    {
        List<int> groups = [RunGate.ReadGroup(request.GitDirectory)];
        if (request.MayWrite)
        {
            groups.Add(RunGate.WriteGroup(request.Worktree));
            groups.Add(writeGroup ?? NoGroup);
        }

        return ["/usr/bin/setpriv", $"--reuid={user}", $"--regid={RunGate.ReadGroup(request.Worktree)}", $"--groups={string.Join(',', groups)}", "--no-new-privs"];
    }

    /// <summary>A program below /home would be gone in the sandbox.</summary>
    private static string[] ProgramDirectory(string program) =>
        program.StartsWith("/home/", StringComparison.Ordinal) || program.StartsWith("/tmp/", StringComparison.Ordinal)
            ? [Path.GetDirectoryName(program)!]
            : [];
}

/// <summary>The control alone: every step needs a runner that registered.</summary>
internal sealed class NoAgentProcesses : IAgentProcesses
{
    private const string Reason = "no connected runner can do it, and the built-in one is switched off.";

    public string? WhyUnavailable(string? harness, AgentConnection? connection = null) => Reason;

    public Task<string?> ProbeAsync(AgentConnection connection, CancellationToken cancellationToken) => Task.FromResult<string?>("no connected runner reaches it.");

    public Task<Dictionary<string, List<string>>> SignInsAsync(CancellationToken cancellationToken) => Task.FromResult(new Dictionary<string, List<string>>());

    public Task<ProcessResult> RunAsync(AgentRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);
}

/// <summary>Starts a process with a chosen environment and collects what it prints.</summary>
internal static partial class ProcessRunner
{
    private const int SigKill = 9;

    /// <param name="variables">Extra variables, such as a token; never on the command line, where others could read it.</param>
    /// <param name="killGroup">The program leads a process group; end what it left behind.</param>
    public static async Task<ProcessResult> RunAsync(
        string program, IEnumerable<string> arguments, string directory, string? input, IEnumerable<string> environment,
        CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? variables = null, bool killGroup = false)
    {
        var start = new System.Diagnostics.ProcessStartInfo(program)
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach (var name in environment)
        {
            // An empty key would hide the sign-in of an agent.
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                start.Environment[name] = value;
            }
        }

        foreach (var (name, value) in variables ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        using var process = new System.Diagnostics.Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new InvalidOperationException($"'{program}' could not be started in '{directory}': {e.Message}", e);
        }

        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.StandardInput.WriteAsync((input ?? string.Empty).AsMemory(), cancellationToken);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The program ended without reading; its exit code tells why.
            }

            await process.WaitForExitAsync(cancellationToken);
            if (killGroup)
            {
                _ = Kill(-process.Id, SigKill);
            }

            return new ProcessResult(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            if (killGroup)
            {
                _ = Kill(-process.Id, SigKill);
            }

            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    internal static extern int Kill(int process, int signal);
}
