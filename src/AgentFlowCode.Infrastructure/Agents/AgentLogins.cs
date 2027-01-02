namespace AgentFlowCode.Infrastructure.Agents;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using AgentFlowCode.Application.Execution;

/// <summary>What the sign-in of a program shows right now.</summary>
/// <param name="Text">What it says, without colours and cursor moves. Kept in memory only.</param>
/// <param name="Links">Addresses it asks to open.</param>
public sealed record AgentLogin(bool IsRunning, string Text, IReadOnlyList<string> Links);

public sealed record LoginInput(string Text);

/// <summary>Leads a person through the sign-in a program brings along (ADR 0072).</summary>
public interface IAgentLogins
{
    /// <summary>OpenCode asks by a list one moves in with the arrow keys; that needs a terminal.</summary>
    static readonly IReadOnlyList<string> Guided = [CodingHarness.Claude, CodingHarness.Codex, CodingHarness.Copilot, CodingHarness.Gemini];

    /// <summary>Null when it cannot be done here.</summary>
    Task<AgentLogin?> StartAsync(string harness, CancellationToken cancellationToken);

    /// <summary>Null when none was started.</summary>
    Task<AgentLogin?> ReadAsync(string harness, CancellationToken cancellationToken);

    Task WriteAsync(string harness, string text, CancellationToken cancellationToken);

    Task StopAsync(string harness, CancellationToken cancellationToken);
}

/// <summary>Where the programs are: in the container of the agents.</summary>
public sealed partial class LocalAgentLogins(CodingAgentOptions options, IAgentProcesses processes, TimeSpan? limit = null) : IAgentLogins, IDisposable
{
    private const string Terminal = "/usr/bin/script";
    private readonly Lock gate = new();
    private readonly Dictionary<string, Session> sessions = new(StringComparer.Ordinal);

    public async Task<AgentLogin?> StartAsync(string harness, CancellationToken cancellationToken)
    {
        if (!IAgentLogins.Guided.Contains(harness) || !File.Exists(options.LoginProgram) || !File.Exists(Terminal))
        {
            return null;
        }

        var wasSignedIn = await this.IsSignedInAsync(harness, cancellationToken);
        Session session;
        lock (this.gate)
        {
            if (this.sessions.TryGetValue(harness, out var running) && running.IsRunning)
            {
                return running.Look();
            }

            running?.Dispose();
            this.sessions[harness] = session = new Session(options.LoginProgram, harness, limit ?? TimeSpan.FromMinutes(10));
        }

        _ = this.EndWhenSignedInAsync(session, harness, wasSignedIn);
        return session.Look();
    }

    public Task<AgentLogin?> ReadAsync(string harness, CancellationToken cancellationToken) => Task.FromResult(this.Of(harness)?.Look());

    public Task WriteAsync(string harness, string text, CancellationToken cancellationToken) => this.Of(harness)?.WriteAsync(text, cancellationToken) ?? Task.CompletedTask;

    public Task StopAsync(string harness, CancellationToken cancellationToken)
    {
        lock (this.gate)
        {
            if (this.sessions.Remove(harness, out var session))
            {
                session.Dispose();
            }
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            foreach (var session in this.sessions.Values)
            {
                session.Dispose();
            }

            this.sessions.Clear();
        }
    }

    private Session? Of(string harness)
    {
        lock (this.gate)
        {
            return this.sessions.GetValueOrDefault(harness);
        }
    }

    private async Task<bool> IsSignedInAsync(string harness, CancellationToken cancellationToken) =>
        (await processes.SignInsAsync(cancellationToken)).GetValueOrDefault(harness)?.Contains("subscription") == true;

    /// <summary>Gemini CLI goes on as a program to talk to; nobody needs it then.</summary>
    private async Task EndWhenSignedInAsync(Session session, string harness, bool wasSignedIn)
    {
        while (!wasSignedIn && session.IsRunning)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (session.IsRunning && await this.IsSignedInAsync(harness, CancellationToken.None))
            {
                await Task.Delay(TimeSpan.FromSeconds(4)); // It may still be writing.
                session.End();
            }
        }
    }

    /// <summary>Text a person can read from what a terminal gets.</summary>
    internal static string Clean(string raw)
    {
        var lines = new List<string>();
        foreach (var line in Control().Replace(Escape().Replace(raw, string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), string.Empty).Split('\n').Select(l => Frame().Replace(l, string.Empty).Trim()))
        {
            // A program draws its screen again and again.
            if (line.Length > 0 && !lines.TakeLast(40).Contains(line))
            {
                lines.Add(line);
            }
        }

        return string.Join('\n', lines.TakeLast(40));
    }

    internal static IReadOnlyList<string> LinksIn(string text) => [.. Link().Matches(text).Select(m => m.Value.TrimEnd('.', ',', ')', ';')).Distinct().TakeLast(3)];

    [GeneratedRegex(@"\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b\[[0-?]*[ -/]*[@-~]|\x1b[()][A-Z0-9]|\x1b[=>78cM]")]
    private static partial Regex Escape();

    [GeneratedRegex(@"[\x00-\x08\x0b-\x1f\x7f-\x9f]")]
    private static partial Regex Control();

    [GeneratedRegex(@"[\u2500-\u259f\u2800-\u28ff]+")]
    private static partial Regex Frame();

    [GeneratedRegex(@"https://[A-Za-z0-9.-]+[^\s""'<>]*")]
    private static partial Regex Link();

    private sealed class Session : IDisposable
    {
        private const int Most = 64_000;
        private readonly Lock gate = new();
        private readonly StringBuilder said = new();
        private readonly List<string> given = [];
        private readonly Process process;
        private readonly Timer timer;
        private bool isOver;

        public Session(string program, string harness, TimeSpan limit)
        {
            // A terminal of its own, so wide that no address is broken; what a person pastes is not shown again.
            var start = new ProcessStartInfo(Terminal, ["-qfec", $"stty cols 1000 rows 60 -echo; exec {program} {harness}", "/dev/null"])
            {
                WorkingDirectory = "/", RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            };
            var kept = LocalAgentProcesses.BasicEnvironment.Select(n => (Name: n, Value: Environment.GetEnvironmentVariable(n))).Where(v => !string.IsNullOrEmpty(v.Value)).ToList();
            start.Environment.Clear();
            kept.ForEach(v => start.Environment[v.Name] = v.Value);
            start.Environment["SHELL"] = "/bin/sh";
            start.Environment["TERM"] = "xterm";
            this.process = Process.Start(start)!;
            _ = this.ListenAsync(this.process.StandardOutput);
            _ = this.ListenAsync(this.process.StandardError);
            this.timer = new Timer(_ => this.End(), null, limit, Timeout.InfiniteTimeSpan);
        }

        public bool IsRunning
        {
            get
            {
                lock (this.gate)
                {
                    return !this.isOver && !this.process.HasExited;
                }
            }
        }

        public AgentLogin Look()
        {
            lock (this.gate)
            {
                var text = Clean(this.said.ToString());
                text = this.given.Where(g => g.Length > 3).Aggregate(text, (t, g) => t.Replace(g, "***", StringComparison.Ordinal));
                return new AgentLogin(!this.isOver && !this.process.HasExited, text, LinksIn(text));
            }
        }

        public async Task WriteAsync(string text, CancellationToken cancellationToken)
        {
            lock (this.gate)
            {
                if (this.isOver || this.process.HasExited)
                {
                    return;
                }

                this.given.Add(text);
            }

            try
            {
                await this.process.StandardInput.WriteAsync(text.AsMemory(), cancellationToken);
                await this.process.StandardInput.FlushAsync(cancellationToken);
                await Task.Delay(150, cancellationToken); // Some take a line end in the same piece as pasted text.
                await this.process.StandardInput.WriteAsync("\r".AsMemory(), cancellationToken);
                await this.process.StandardInput.FlushAsync(cancellationToken);
            }
            catch (IOException)
            {
                // It has just ended; the next look says so.
            }
        }

        public void End()
        {
            lock (this.gate)
            {
                if (this.isOver)
                {
                    return;
                }

                this.isOver = true;
                try
                {
                    this.process.Kill(entireProcessTree: true);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
                {
                    // Gone already.
                }
            }
        }

        public void Dispose()
        {
            this.End();
            this.timer.Dispose();
        }

        private async Task ListenAsync(StreamReader from)
        {
            var piece = new char[2000];
            try
            {
                while (await from.ReadAsync(piece) is > 0 and var count)
                {
                    lock (this.gate)
                    {
                        this.said.Append(piece, 0, count);
                        if (this.said.Length > Most)
                        {
                            this.said.Remove(0, this.said.Length - Most);
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // The program has ended.
            }
        }
    }
}

/// <summary>The same over the socket of the container (ADR 0038).</summary>
public sealed class RemoteAgentLogins(string socket) : IAgentLogins, IDisposable
{
    private readonly HttpClient http = UnixSocketClient.Create(socket);

    public Task<AgentLogin?> StartAsync(string harness, CancellationToken cancellationToken) => this.AskAsync(HttpMethod.Post, harness, null, cancellationToken);

    public Task<AgentLogin?> ReadAsync(string harness, CancellationToken cancellationToken) => this.AskAsync(HttpMethod.Get, harness, null, cancellationToken);

    public Task WriteAsync(string harness, string text, CancellationToken cancellationToken) => this.AskAsync(HttpMethod.Post, harness + "/input", new LoginInput(text), cancellationToken);

    public Task StopAsync(string harness, CancellationToken cancellationToken) => this.AskAsync(HttpMethod.Delete, harness, null, cancellationToken);

    public void Dispose() => this.http.Dispose();

    private async Task<AgentLogin?> AskAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(method, $"/login/{path}") { Content = body is null ? null : JsonContent.Create(body) };
        try
        {
            using var answer = await this.http.SendAsync(request, patience.Token);
            return answer.StatusCode == HttpStatusCode.OK ? await answer.Content.ReadFromJsonAsync<AgentLogin>(patience.Token) : null;
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null; // The page says elsewhere that the container does not answer.
        }
    }
}

/// <summary>Without agents here there is nothing to sign in.</summary>
public sealed class NoAgentLogins : IAgentLogins
{
    public Task<AgentLogin?> StartAsync(string harness, CancellationToken cancellationToken) => Task.FromResult<AgentLogin?>(null);

    public Task<AgentLogin?> ReadAsync(string harness, CancellationToken cancellationToken) => Task.FromResult<AgentLogin?>(null);

    public Task WriteAsync(string harness, string text, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(string harness, CancellationToken cancellationToken) => Task.CompletedTask;
}
