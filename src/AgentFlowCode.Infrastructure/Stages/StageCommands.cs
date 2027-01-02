namespace AgentFlowCode.Infrastructure.Stages;

using AgentFlowCode.Application.Execution;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;

/// <summary>Configuration section "Stages" (ADR 0043).</summary>
public sealed class StageOptions
{
    public const string SectionName = "Stages";

    /// <summary>Socket of the container that has the credentials of the stages.</summary>
    public string Socket { get; set; } = string.Empty;

    /// <summary>Runs the commands in this process: in that container, or while developing.</summary>
    public bool RunHere { get; set; }

    /// <summary>Keeps the host keys of the servers.</summary>
    public string StateDirectory { get; set; } = string.Empty;

    /// <summary>Only for the container: where the worktrees are.</summary>
    public string WorktreeRoot { get; set; } = string.Empty;

    public int TimeoutMinutes { get; set; } = 60;

    public int PollSeconds { get; set; } = 10;

    /// <summary>How long a stage may take to answer after a deployment.</summary>
    public int HealthMinutes { get; set; } = 5;
}

/// <param name="Worktree">Directory the command starts in; not used for ssh.</param>
public sealed record StageCommand(
    StageReach ReachedBy, string Target, string Command, string? CredentialEnvVar, string Worktree, string Stage, string Commit, string Action);

public interface IStageCommands
{
    Task<ProcessResult> RunAsync(StageCommand command, CancellationToken cancellationToken);
}

/// <summary>Runs the command of a stage with the credential of this stage and no other one.</summary>
public sealed partial class LocalStageCommands(StageOptions options) : IStageCommands
{
    [GeneratedRegex(@"^(ssh://)?[A-Za-z0-9_][A-Za-z0-9._@:-]*$")]
    public static partial Regex SshTarget { get; }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    public static partial Regex VariableName { get; }

    public async Task<ProcessResult> RunAsync(StageCommand command, CancellationToken cancellationToken)
    {
        string? credential = null;
        if (command.CredentialEnvVar is { } name
            && (!VariableName.IsMatch(name) || (credential = Environment.GetEnvironmentVariable(name)) is not { Length: > 0 }))
        {
            throw new InvalidOperationException($"The variable '{name}' with the credential of '{command.Stage}' is not set where the stages are reached from.");
        }

        var home = Directory.CreateTempSubdirectory("stage-").FullName.Replace('\\', '/'); // Mode 0700.
        try
        {
            var variables = new Dictionary<string, string>
            {
                ["HOME"] = home, ["STAGE"] = command.Stage, ["COMMIT"] = command.Commit, ["ACTION"] = command.Action,
            };
            var script = command.Command;
            var directory = command.Worktree;
            string[] arguments;
            if (command.ReachedBy is StageReach.Ssh or StageReach.Docker)
            {
                variables["STAGE_SSH_CONFIG"] = await this.WriteSshConfigAsync(home, credential, cancellationToken);
            }

            switch (command.ReachedBy)
            {
                case StageReach.Ssh:
                    if (!SshTarget.IsMatch(command.Target))
                    {
                        throw new InvalidOperationException($"'{command.Target}' is not user@host.");
                    }

                    var set = string.Concat(new[] { "STAGE", "COMMIT", "ACTION" }.Select(v => $"export {v}={Quote(variables[v])}; "));
                    arguments = ["ssh", "-F", variables["STAGE_SSH_CONFIG"], command.Target, set + script];
                    directory = home;
                    break;
                case StageReach.Docker:
                    variables["DOCKER_HOST"] = command.Target;
                    arguments = ["/bin/sh", "-c", script];
                    break;
                case StageReach.Kubernetes:
                    var config = Path.Combine(home, "kubeconfig");
                    await WriteSecretAsync(config, credential ?? throw new InvalidOperationException($"'{command.Stage}' needs the variable with its kubeconfig."), cancellationToken);
                    variables["KUBECONFIG"] = config;
                    var parts = command.Target.Split('/', 2);
                    script = $"kubectl config use-context {Quote(parts[0])} >/dev/null && "
                        + (parts.Length == 2 ? $"kubectl config set-context --current --namespace={Quote(parts[1])} >/dev/null && " : string.Empty)
                        + "{ " + script + "\n}";
                    arguments = ["/bin/sh", "-c", script];
                    break;
                default:
                    throw new InvalidOperationException($"'{command.Stage}' is not reached by a command.");
            }

            // On Windows the shell of git knows ssh and /bin/sh.
            var result = OperatingSystem.IsWindows()
                ? await ProcessRunner.RunAsync(LocalAgentProcesses.WindowsShell, ["-l", "-c", "cd \"$0\" && exec \"$@\"", directory, .. arguments], directory, null, LocalAgentProcesses.BasicEnvironment, cancellationToken, variables)
                : await ProcessRunner.RunAsync(
                "/usr/bin/setsid", ["--wait", .. arguments], directory, null, LocalAgentProcesses.BasicEnvironment, cancellationToken, variables, killGroup: true);
            return credential is null ? result : result with { Output = Hide(result.Output, credential), Error = Hide(result.Error, credential) };
        }
        finally
        {
            OwnFiles.DeleteFolder(home);
        }
    }

    private async Task<string> WriteSshConfigAsync(string home, string? key, CancellationToken cancellationToken)
    {
        var state = options.StateDirectory.Length > 0 ? options.StateDirectory : home;
        var lines = new List<string>
        {
            "Host *", "BatchMode yes", "ConnectTimeout 15", "ServerAliveInterval 30",
            // The first key a server shows is kept; another one later is refused.
            "StrictHostKeyChecking accept-new", $"UserKnownHostsFile {Path.Combine(state, "known_hosts").Replace('\\', '/')}",
        };
        if (key is not null)
        {
            var file = Path.Combine(home, "key");
            await WriteSecretAsync(file, key.Replace("\\n", "\n", StringComparison.Ordinal).TrimEnd() + "\n", cancellationToken);
            lines.AddRange([$"IdentityFile {file.Replace('\\', '/')}", "IdentitiesOnly yes"]);
        }

        var config = Path.Combine(home, "ssh_config");
        await File.WriteAllLinesAsync(config, lines, cancellationToken);
        return config;
    }

    private static async Task WriteSecretAsync(string path, string text, CancellationToken cancellationToken)
    {
        await using var file = OwnFiles.Create(path);
        await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text), cancellationToken);
    }

    private static string Quote(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static string Hide(string text, string secret) => text.Replace(secret.Trim(), "***", StringComparison.Ordinal);
}

/// <summary>Hands the command to the container with the credentials.</summary>
public sealed class RemoteStageCommands(string socket) : IStageCommands, IDisposable
{
    private readonly HttpClient http = UnixSocketClient.Create(socket);

    public async Task<ProcessResult> RunAsync(StageCommand command, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await this.http.PostAsJsonAsync("/stage", command, cancellationToken);
            return response.IsSuccessStatusCode
                ? (await response.Content.ReadFromJsonAsync<ProcessResult>(cancellationToken))!
                : throw new InvalidOperationException(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (HttpRequestException e)
        {
            throw new InvalidOperationException($"The container that reaches the stages does not answer at {socket}: {e.Message}", e);
        }
    }

    public void Dispose() => this.http.Dispose();
}
