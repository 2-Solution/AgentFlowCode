namespace AgentFlowCode.Infrastructure.Agents;

/// <summary>Configuration section "CodingAgents" (ADR 0034). Off unless switched on.</summary>
public sealed class CodingAgentOptions
{
    public const string SectionName = "CodingAgents";

    public bool Enabled { get; set; }

    /// <summary>Directory for the worktrees, one per run.</summary>
    public string WorktreeRoot { get; set; } = string.Empty;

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

    /// <summary>NAMES of environment variables the program gets besides the basic ones (ADR 0012).</summary>
    public List<string> PassEnvironment { get; set; } = [];
}
