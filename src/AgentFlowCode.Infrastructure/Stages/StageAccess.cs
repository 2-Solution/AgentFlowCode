namespace AgentFlowCode.Infrastructure.Stages;

using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.Extensions.Options;

/// <summary>Reaches the stages by pipeline, ssh, docker, kubernetes or address (ADR 0043).</summary>
public sealed partial class StageAccess(IHttpClientFactory httpClients, IPipelines pipelines, IAgentProcesses runners, IOptions<StageOptions> options) : IStageAccess
{
    public const string HttpClientName = "Stages";

    private readonly StageOptions options = options.Value;
    private readonly IStageCommands? commands =
        options.Value.RunHere ? new LocalStageCommands(options.Value)
        : options.Value.Socket.Length > 0 ? new RemoteStageCommands(options.Value.Socket) : null;

    public async Task<CommandResult> ChangeAsync(ProjectStage stage, StageChange change, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(this.options.TimeoutMinutes));
        try
        {
            return stage.ReachedBy == StageReach.Pipeline
                ? await this.RunPipelineAsync(stage, change, timeout.Token)
                : await this.RunCommandAsync(stage, change, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new CommandResult(false, $"Stopped after {this.options.TimeoutMinutes} minutes.");
        }
    }

    public async Task<StageStatus> LookAsync(ProjectStage stage, CancellationToken cancellationToken)
    {
        var address = stage.HealthAddress ?? stage.Address;
        if (address is null)
        {
            return new StageStatus(null, null, "no address");
        }

        var (healthy, _, details) = await this.GetAsync(address, cancellationToken);
        if (!healthy || stage.VersionAddress is null)
        {
            return new StageStatus(healthy, null, details);
        }

        var (known, text, _) = await this.GetAsync(stage.VersionAddress, cancellationToken);
        return new StageStatus(true, known ? ReadVersion(text) : null, details);
    }

    public Task<LoadReport> LoadAsync(ProjectStage stage, LoadSpec load, CancellationToken cancellationToken) =>
        stage.Kind == StageKind.Production
            ? throw new InvalidOperationException($"'{stage.Name}' is production; load tests never run there.")
            : LoadGenerator.RunAsync(httpClients.CreateClient(HttpClientName), new Uri(new Uri(stage.Address!), load.Path), load, cancellationToken);

    private async Task<CommandResult> RunPipelineAsync(ProjectStage stage, StageChange change, CancellationToken cancellationToken)
    {
        var branch = change.Branch
            ?? throw new InvalidOperationException($"'{stage.Name}' is reached by a pipeline, and the code host does not have this commit yet; put 'Open pull request' before the deployment.");
        var pipeline = await pipelines.StartAsync(
            change.Repository, stage.Target ?? string.Empty, branch,
            new Dictionary<string, string> { ["stage"] = stage.Name, ["commit"] = change.Commit, ["action"] = Name(change.Action) }, cancellationToken);
        while (true)
        {
            var state = await pipelines.StateAsync(change.Repository, pipeline, cancellationToken);
            if (state is CheckState.Passed or CheckState.Failed)
            {
                return new CommandResult(state == CheckState.Passed, pipeline.Url);
            }

            await Task.Delay(TimeSpan.FromSeconds(this.options.PollSeconds), cancellationToken);
        }
    }

    private async Task<CommandResult> RunCommandAsync(ProjectStage stage, StageChange change, CancellationToken cancellationToken)
    {
        var command = change.Action == StageAction.Rollback ? stage.RollbackCommand : stage.DeployCommand;
        if (stage.ReachedBy == StageReach.Address || string.IsNullOrWhiteSpace(command))
        {
            throw new InvalidOperationException($"Nothing is set for '{stage.Name}' that could do this ({Name(change.Action)}).");
        }

        if (stage.ReachedBy == StageReach.Runner)
        {
            return Said(await this.RunThereAsync(stage, command, change, cancellationToken));
        }

        if (this.commands is null)
        {
            throw new InvalidOperationException("Commands on stages are not set up here (Stages:Socket).");
        }

        return Said(await this.commands.RunAsync(
            new StageCommand(stage.ReachedBy, stage.Target ?? string.Empty, command, stage.CredentialEnvVar, change.Worktree.Path, stage.Name, change.Commit, Name(change.Action)),
            cancellationToken));
    }

    /// <summary>
    /// On a runner that stands where the stage can be reached. It gets the code like any other
    /// step, and the credentials lie there: the command names them as STEP_..., so nothing else does.
    /// </summary>
    private async Task<ProcessResult> RunThereAsync(ProjectStage stage, string command, StageChange change, CancellationToken cancellationToken)
    {
        string Set(string name, string value) => $"export {name}='{value.Replace("'", "'\\''", StringComparison.Ordinal)}'; ";
        return await runners.RunAsync(
            new AgentRequest(
                change.Worktree.Path, await CodingAgents.CommonDirectoryAsync(change.Worktree, cancellationToken), null,
                Set("STAGE", stage.Name) + Set("COMMIT", change.Commit) + Set("ACTION", Name(change.Action)) + command, MayWrite: false, MayUseShell: true)
            {
                Needs = Labels(stage.Target), Keys = [.. StepKey.Matches(command).Select(m => m.Value).Distinct()], Once = true,
            },
            cancellationToken);
    }

    public static IReadOnlyList<string> Labels(string? target) => (target ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [System.Text.RegularExpressions.GeneratedRegex(@"\bSTEP_[A-Z0-9_]{1,60}\b")]
    private static partial System.Text.RegularExpressions.Regex StepKey { get; }

    private static CommandResult Said(ProcessResult result)
    {
        var text = (result.Output + "\n" + result.Error).Trim();
        return new CommandResult(result.ExitCode == 0, text.Length > 6000 ? "…" + text[^6000..] : text);
    }

    private async Task<(bool Ok, string Text, string Details)> GetAsync(string address, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClients.CreateClient(HttpClientName).GetAsync(address, cancellationToken);
            return (response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(cancellationToken), $"answers with {(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or UriFormatException
            || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return (false, string.Empty, "does not answer");
        }
    }

    internal static string? ReadVersion(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is JsonObject json)
            {
                text = (json["commit"] ?? json["version"])?.ToString() ?? string.Empty;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Plain text.
        }

        text = text.Trim().Trim('"');
        return text.Length is > 0 and <= 100 && !text.Contains('<') ? text : null;
    }

    private static string Name(StageAction action) => action.ToString().ToLowerInvariant();
}
