namespace AgentFlowCode.Application.WorkflowModeling;

using AgentFlowCode.Domain;

/// <summary>A step with fixed rules that the system does itself (YAML <c>kind: System</c>, ADR 0035).</summary>
/// <param name="Operation">One of <see cref="SystemOperation"/>.</param>
/// <param name="Commands">Shell commands of <see cref="SystemOperation.Checks"/>.</param>
/// <param name="OnFailure">Step that gets the output of a failed check; null ends the run.</param>
/// <param name="MaxLoops">How often a failure goes back.</param>
public sealed record SystemSpec(string Operation, IReadOnlyList<string> Commands, string? OnFailure, int MaxLoops)
{
    /// <summary>Name of the stage of the project (ADR 0043).</summary>
    public string? Stage { get; init; }

    /// <summary>End-to-end tests without a stage: starts the application in the worktree.</summary>
    public string? Start { get; init; }

    /// <summary>Where the started application answers.</summary>
    public string? Address { get; init; }

    public LoadSpec? Load { get; init; }

    /// <summary>State an updated ticket gets; null only comments.</summary>
    public BacklogItemState? State { get; init; }

    /// <summary>How many items of a wave run at the same time.</summary>
    public int? Limit { get; init; }

    /// <summary>Notify: channel of the server and what to say.</summary>
    public string? Channel { get; init; }

    public string? Message { get; init; }

    /// <summary>An own step type and its version, such as changelog@3 (ADR 0066).</summary>
    public string? Uses { get; init; }

    /// <summary>The values of its form.</summary>
    public IReadOnlyDictionary<string, string>? With { get; init; }

    /// <summary>An own step type for an agent: who does it.</summary>
    public string? Harness { get; init; }

    public const int MaxMessage = 2000;
    public const int DefaultLimit = 2;
    public const int MaxLimit = 20;
}

/// <summary>A load test and its limits (ADR 0044).</summary>
/// <param name="Path">Path below the address of the stage.</param>
/// <param name="Users">Requests at the same time.</param>
/// <param name="P95Ms">95 of 100 requests must be answered within this.</param>
public sealed record LoadSpec(string Path, int Users, int Seconds, int P95Ms, double ErrorPercent)
{
    public const int MaxUsers = 200;
    public const int MaxSeconds = 600;

    public static readonly LoadSpec Default = new("/", 10, 30, 500, 1);

    public bool IsValid => this.Path is ['/', ..] && this.Path is not ['/', '/' or '\\', ..] && this.Users is > 0 and <= MaxUsers && this.Seconds is > 0 and <= MaxSeconds
        && this.P95Ms > 0 && this.ErrorPercent is >= 0 and < 100;
}

public static class SystemOperation
{
    /// <summary>Runs commands in the worktree; the exit code decides.</summary>
    public const string Checks = "checks";

    /// <summary>Pushes the branch and opens a pull request, or updates the one there is.</summary>
    public const string OpenPullRequest = "openPullRequest";

    /// <summary>Waits for the checks of the code host.</summary>
    public const string AwaitChecks = "awaitChecks";

    /// <summary>Merges the pull request; refused unless this commit passed its checks.</summary>
    public const string MergePullRequest = "mergePullRequest";

    /// <summary>Brings the commit to a stage.</summary>
    public const string Deploy = "deploy";

    /// <summary>Waits until the stage answers and runs the commit.</summary>
    public const string VerifyStage = "verifyStage";

    /// <summary>Brings back the last commit that passed the stage.</summary>
    public const string Rollback = "rollback";

    /// <summary>Runs browser tests against a stage, or against the application started in the worktree.</summary>
    public const string EndToEndTests = "endToEndTests";

    /// <summary>Puts load on a test stage; the limits decide.</summary>
    public const string LoadTest = "loadTest";

    /// <summary>Sets the state of the ticket and comments plan, result and pull request (ADR 0045).</summary>
    public const string UpdateTicket = "updateTicket";

    /// <summary>Writes the approved plan of a triage into the backlog (ADR 0046).</summary>
    public const string ApplyPlan = "applyPlan";

    /// <summary>Starts the items wave by wave and waits for them.</summary>
    public const string StartWaves = "startWaves";

    /// <summary>Waits until a person with write access approves the pull request or asks for changes.</summary>
    public const string AwaitReview = "awaitReview";

    /// <summary>Tells people something over a channel of the server.</summary>
    public const string Notify = "notify";

    /// <summary>A step of an own type; written as kind: Step (ADR 0066).</summary>
    public const string Own = "step";

    public static bool IsOnBacklog(string? operation) => operation is UpdateTicket or ApplyPlan or StartWaves;

    public static bool NeedsRepository(string? operation) => !IsOnBacklog(operation) && operation != Notify;

    public static readonly IReadOnlyList<string> All = [UpdateTicket, ApplyPlan, StartWaves, Checks, EndToEndTests, LoadTest, OpenPullRequest, AwaitChecks, AwaitReview, MergePullRequest, Deploy, VerifyStage, Rollback, Notify];

    public static bool NeedsStage(string? operation) => operation is Deploy or VerifyStage or Rollback or LoadTest;

    public static bool HasCommands(string? operation) => operation is Checks or EndToEndTests;
}

/// <summary>What an agent may use in a step (YAML <c>agent.tools</c>).</summary>
public static class AgentTool
{
    public const string Read = "read";
    public const string Write = "write";
    public const string Shell = "shell";

    /// <summary>The ticket of the run and what is linked with it, read only (ADR 0067).</summary>
    public const string Tickets = "tickets";

    /// <summary>Comments on them.</summary>
    public const string Comment = "comment";

    /// <summary>Before the name of a tool server: what only reads, or everything it may be used for.</summary>
    public const string Server = "mcp:";
    public const string ServerWrite = "mcp-write:";

    public static readonly IReadOnlyList<string> All = [Read, Write, Shell];

    public static bool IsKnown(string tool) => All.Contains(tool) || tool is Tickets or Comment || ServerOf(tool) is { Length: > 0 };

    /// <summary>The tool server it names, or null.</summary>
    public static string? ServerOf(string tool) =>
        tool.StartsWith(ServerWrite, StringComparison.Ordinal) ? tool[ServerWrite.Length..].Trim() : tool.StartsWith(Server, StringComparison.Ordinal) ? tool[Server.Length..].Trim() : null;

    /// <summary>Only the implementer writes unless the workflow says otherwise.</summary>
    public static IReadOnlyList<string> DefaultFor(string role) =>
        string.Equals(role, "implementer", StringComparison.OrdinalIgnoreCase) ? All : [Read, Shell];
}
