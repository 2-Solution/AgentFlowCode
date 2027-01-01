namespace AgentFlowCode.Application.Execution;

using System.Text.RegularExpressions;

/// <param name="Path">Step, number of its execution and name, such as "e2e/1/report/index.html".</param>
public sealed record RunResultFile(string Path, string NodeId, int Number, long Size);

/// <summary>Files a run leaves for a person: screenshots, reports, designs (ADR 0044).</summary>
public interface IRunResults
{
    /// <summary>Takes the files out of a directory a program wrote.</summary>
    /// <returns>How many were kept.</returns>
    int Keep(Guid runId, string nodeId, string directory);

    void Write(Guid runId, string nodeId, IReadOnlyDictionary<string, string> files);

    IReadOnlyList<RunResultFile> List(Guid runId);

    /// <summary>Full path of a file of this run, or null.</summary>
    string? Find(Guid runId, string path);
}

/// <summary>
/// The designer hands over its screens as blocks in its answer. So it needs no
/// right to write files, and the implementer gets them with the approved plan.
/// </summary>
public static partial class DesignFiles
{
    public const string Instruction = """
        Hand over every screen as one complete HTML file with its styles inside and
        without anything loaded from elsewhere, each in a block of this form:
        ```design name-of-the-screen.html
        <!doctype html>
        ...
        ```
        """;

    public static IReadOnlyDictionary<string, string> Extract(string answer)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match block in Block().Matches(answer))
        {
            files[block.Groups["name"].Value] = block.Groups["text"].Value;
        }

        return files;
    }

    [GeneratedRegex(@"^```design[ \t]+(?<name>[A-Za-z0-9][A-Za-z0-9._-]{0,80}\.(html|svg|md))[ \t]*\r?\n(?<text>.*?)\r?\n```", RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();
}
