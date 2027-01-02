namespace AgentFlowCode.Application.Processes;

/// <summary>Processes to begin with; each is a file like every other and free to change (ADR 0068).</summary>
public static class ProcessTemplates
{
    private static readonly string[] Names = ["kanban", "scrum", "specification", "fixed-time", "hotfix", "simple"];

    /// <summary>The usual one comes first.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Names.Select(Read)];

    private static string Read(string name)
    {
        using var stream = typeof(ProcessTemplates).Assembly.GetManifestResourceStream($"Processes.{name}.yaml")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
