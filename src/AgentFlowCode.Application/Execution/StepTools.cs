namespace AgentFlowCode.Application.Execution;

using System.Text.Json.Nodes;
using AgentFlowCode.Domain;

/// <param name="Schema">JSON schema of the arguments.</param>
/// <param name="Changes">It changes something outside, so the step must be allowed to.</param>
public sealed record StepTool(string Name, string Description, JsonObject Schema, bool Changes = false);

public sealed record StepToolResult(bool Succeeded, string Text);

/// <summary>
/// What an agent may use besides its files while one step runs (ADR 0067). It is
/// answered by the control: no token and no address reaches the runner or the agent.
/// </summary>
public interface IStepTools
{
    Task<IReadOnlyList<StepTool>> ListAsync(CancellationToken cancellationToken);

    Task<StepToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken);
}

/// <summary>Keeps which tools a run used, never what was said.</summary>
public interface IToolUseStore
{
    Task AddAsync(ToolUse use, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ToolUse>> ListAsync(Guid runId, CancellationToken cancellationToken = default);
}

/// <summary>The tools of one step from all its sources, each use recorded with the run.</summary>
public sealed class RecordedTools(Guid runId, string nodeId, IReadOnlyList<IStepTools> sources, IToolUseStore? uses) : IStepTools
{
    /// <summary>An agent that goes round in circles must not do so at the cost of others.</summary>
    public const int MaxCalls = 200;

    /// <summary>More than this an agent cannot read at once.</summary>
    public const int MaxText = 60_000;

    private int calls;

    public async Task<IReadOnlyList<StepTool>> ListAsync(CancellationToken cancellationToken)
    {
        var all = new List<StepTool>();
        foreach (var source in sources)
        {
            all.AddRange(await source.ListAsync(cancellationToken));
        }

        return [.. all.DistinctBy(t => t.Name)];
    }

    public async Task<StepToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref this.calls) > MaxCalls)
        {
            return new StepToolResult(false, $"This step has used its {MaxCalls} calls of tools. Go on with what you know.");
        }

        IStepTools? source = null;
        foreach (var candidate in sources)
        {
            if ((await candidate.ListAsync(cancellationToken)).Any(t => t.Name == name))
            {
                source = candidate;
                break;
            }
        }

        if (source is null)
        {
            return new StepToolResult(false, "There is no such tool in this step.");
        }

        StepToolResult result;
        try
        {
            result = await source.CallAsync(name, arguments, cancellationToken);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            result = new StepToolResult(false, e.Message);
        }

        if (uses is not null)
        {
            await uses.AddAsync(
                new ToolUse { RunId = runId, NodeId = nodeId, Tool = name, About = About(arguments), Problem = result.Succeeded ? null : Cut(result.Text, 500) }, cancellationToken);
        }

        return result.Text.Length <= MaxText ? result : result with { Text = result.Text[..MaxText] + $"\n… cut; the whole has {result.Text.Length} characters." };
    }

    /// <summary>Which ticket or page it was about, where the arguments name one.</summary>
    private static string? About(JsonObject arguments) =>
        new[] { "key", "id", "path", "url", "uri", "query" }.Select(n => arguments[n] is JsonValue value ? value.ToString() : null).FirstOrDefault(v => !string.IsNullOrEmpty(v)) is { } about ? Cut(about, 200) : null;

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
