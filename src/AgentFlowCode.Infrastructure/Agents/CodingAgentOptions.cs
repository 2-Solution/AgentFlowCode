namespace AgentFlowCode.Infrastructure.Agents;

/// <summary>Configuration section "CodingAgents" (ADR 0034). Off unless switched on.</summary>
public sealed class CodingAgentOptions
{
    public const string SectionName = "CodingAgents";

    public bool Enabled { get; set; }

    /// <summary>False: no step runs beside the control, only on runners that registered (ADR 0060).</summary>
    public bool BuiltIn { get; set; } = true;

    /// <summary>Directory for the worktrees, one per run.</summary>
    public string WorktreeRoot { get; set; } = string.Empty;

    /// <summary>
    /// Home directories of the agents, one per harness. They hold the sign-in
    /// of the agent and nothing of the user's: no tracker or git credentials.
    /// </summary>
    public string HomeRoot { get; set; } = string.Empty;

    /// <summary>
    /// False only where a container that sees nothing but the worktree already
    /// is the sandbox.
    /// </summary>
    public bool UseBubblewrap { get; set; } = true;

    /// <summary>Directories below /home that programs and checks need, read-only.</summary>
    public List<string> ReadOnlyPaths { get; set; } = [];

    /// <summary>
    /// Socket of the container of the agents (ADR 0038). When set, programs
    /// run there and their settings are the ones of that container.
    /// </summary>
    public string Socket { get; set; } = string.Empty;

    /// <summary>File with the hosts an administrator allowed, read by the proxy (ADR 0072); empty: the proxy is not ours.</summary>
    public string HostsFile { get; set; } = string.Empty;

    /// <summary>Directory for copies of the repositories; empty puts the worktrees into the repository itself.</summary>
    public string CloneRoot { get; set; } = string.Empty;

    /// <summary>The only directory of repositories on this server; a location is relative to it.</summary>
    public string LocalRoot { get; set; } = string.Empty;

    /// <summary>Without bubblewrap: system user of the commands of check steps.</summary>
    public int? CheckUserId { get; set; }

    /// <summary>Without bubblewrap: group that may write the worktrees.</summary>
    public int? WriteGroupId { get; set; }

    /// <summary>Answers "status" with a line "name: signed in" per agent.</summary>
    public string LoginProgram { get; set; } = "/usr/local/bin/agent-login";

    /// <summary>Without bubblewrap: starts a program so that it cannot signal those of other runs (ADR 0050).</summary>
    public string ConfineProgram { get; set; } = "/usr/local/bin/confine";

    /// <summary>A step that runs longer is stopped.</summary>
    public int StepTimeoutMinutes { get; set; } = 60;

    /// <summary>Program per harness; a harness without an entry is not available.</summary>
    public Dictionary<string, HarnessOptions> Harnesses { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class HarnessOptions
{
    /// <summary>Full path of the program.</summary>
    public string Command { get; set; } = string.Empty;

    public string? Model { get; set; }

    /// <summary>OpenCode only: own model server with the interface of OpenAI, such as LocalAI; Model is then its name there.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>NAME of the variable with the key of that server.</summary>
    public string? BaseUrlKeyVariable { get; set; }

    /// <summary>Further arguments, such as the provider of the model.</summary>
    public List<string> Arguments { get; set; } = [];

    /// <summary>Without bubblewrap: system user of this agent; no other one can read its sign-in.</summary>
    public int? UserId { get; set; }

    /// <summary>NAMES of environment variables the program gets besides the basic ones (ADR 0012).</summary>
    public List<string> PassEnvironment { get; set; } = [];

    /// <summary>NAMES of those that sign the program in on their own; not the key of another provider.</summary>
    public List<string> KeyVariables { get; set; } = [];
}
