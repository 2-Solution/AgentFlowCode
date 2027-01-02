namespace AgentFlowCode.Infrastructure.Distribution;

using System.Text.Json;
using System.Text.Json.Serialization;
using AgentFlowCode.Infrastructure.Agents;

/// <summary>
/// What control and runner say to each other (ADR 0060). The runner asks, always;
/// what is for it comes back as events in the CloudEvents format.
/// </summary>
public static class RunnerProtocol
{
    public const string StepRequested = "agentflowcode.step.requested";
    public const string StepCancelled = "agentflowcode.step.cancelled";
    public const string StepFinished = "agentflowcode.step.finished";
    public const string QuestionAsked = "agentflowcode.question.asked";
    public const string EventType = "application/cloudevents+json";
    public const string BatchType = "application/cloudevents-batch+json";

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <param name="Subject">The step it is about.</param>
public sealed record CloudEvent(string Id, string Source, string Type, Guid Subject, DateTimeOffset Time, JsonElement? Data)
{
    public string Specversion { get; init; } = "1.0";

    public static CloudEvent Of(string source, string type, Guid subject, object? data = null) =>
        new(Guid.NewGuid().ToString(), source, type, subject, DateTimeOffset.UtcNow, data is null ? null : JsonSerializer.SerializeToElement(data, RunnerProtocol.Json));

    public T Read<T>() => this.Data is { } data && data.Deserialize<T>(RunnerProtocol.Json) is { } value
        ? value : throw new InvalidOperationException($"The event '{this.Type}' has no data.");
}

public sealed record RunnerRegistration(string Code, string Name, string System, string Version, List<string>? Labels);

public sealed record RunnerRegistered(Guid Id, string Name, string Key);

/// <summary>Said with every question for work; it is also the sign that the runner is there.</summary>
/// <param name="Slots">How many steps it does at the same time.</param>
/// <param name="Active">Steps it has; what the control does not know of is to be stopped.</param>
/// <param name="Programs">Coding agents that are installed.</param>
/// <param name="SignIns">How each of them is signed in there.</param>
public sealed record RunnerHello(int Slots, List<Guid> Active, string Version, List<string> Programs, Dictionary<string, List<string>> SignIns);

/// <param name="Run">Name of the worktree; a step of the same one finds what the one before left.</param>
/// <param name="Commit">What the branch of the run stands at.</param>
/// <param name="State">A commit with the files as they are now, also those nobody committed.</param>
/// <param name="HasTools">The step has tools; the runner brings what the agent asks them to the control.</param>
/// <param name="Place">The worktree at the control; where the text names it, the runner puts its own.</param>
public sealed record StepOrder(string Run, string Commit, string State, string Place, string? Harness, string Text, bool MayWrite, bool MayUseShell, AgentConnection? Connection, IReadOnlyList<string>? Keys = null, bool HasTools = false);

/// <param name="State">A commit with the files afterwards, when the step may write and did.</param>
/// <param name="Refusal">Why it did not run at all.</param>
public sealed record StepOutcome(int ExitCode, string Output, string Error, string? State, string? Refusal);
