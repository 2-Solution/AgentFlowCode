namespace AgentFlowCode.Infrastructure.Agents;

using AgentFlowCode.Application.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>Configuration section "Results" (ADR 0044).</summary>
public sealed class ResultOptions
{
    public const string SectionName = "Results";

    public string Root { get; set; } = Path.Combine(Path.GetTempPath(), "agentflow-results");

    public int MaxFiles { get; set; } = 500;

    public long MaxBytes { get; set; } = 100_000_000;
}

/// <summary>Keeps results below one directory: run / step / number of the execution.</summary>
public sealed class RunResults(IOptions<ResultOptions> options, ILogger<RunResults> logger) : IRunResults
{
    private readonly ResultOptions options = options.Value;

    public int Keep(Guid runId, string nodeId, string directory)
    {
        var source = new DirectoryInfo(directory);
        if (!source.Exists || source.LinkTarget is not null)
        {
            return 0;
        }

        // An agent wrote the tests: a link could point at a file only we can read.
        var found = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Device, IgnoreInaccessible = true };
        string? target = null;
        var (count, bytes) = (0, 0L);
        foreach (var file in source.EnumerateFiles("*", found))
        {
            if (++count > this.options.MaxFiles || (bytes += file.Length) > this.options.MaxBytes)
            {
                logger.LogWarning("Run {RunId}, step {NodeId}: too many results, the rest was left out", runId, nodeId);
                count--;
                break;
            }

            target ??= this.NewDirectory(runId, nodeId);
            var path = Path.Combine(target, Path.GetRelativePath(source.FullName, file.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            file.CopyTo(path);
        }

        return count;
    }

    public void Write(Guid runId, string nodeId, IReadOnlyDictionary<string, string> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        var target = this.NewDirectory(runId, nodeId);
        foreach (var (name, text) in files)
        {
            File.WriteAllText(Path.Combine(target, Path.GetFileName(name)), text);
        }
    }

    public IReadOnlyList<RunResultFile> List(Guid runId)
    {
        var root = new DirectoryInfo(this.RootOf(runId));
        return !root.Exists ? [] :
        [
            .. from file in root.EnumerateFiles("*", SearchOption.AllDirectories)
               let path = Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/')
               let parts = path.Split('/')
               orderby path
               select new RunResultFile(path, parts[0], int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), file.Length),
        ];
    }

    public string? Find(Guid runId, string path)
    {
        var root = this.RootOf(runId) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(root, path));
        return file.StartsWith(root, StringComparison.Ordinal) && File.Exists(file) ? file : null;
    }

    private string RootOf(Guid runId) => Path.GetFullPath(Path.Combine(this.options.Root, runId.ToString("N")));

    private string NewDirectory(Guid runId, string nodeId)
    {
        // Ids of steps are free text.
        var name = new string([.. nodeId.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_')]);
        var step = Path.Combine(this.RootOf(runId), name);
        var number = Directory.Exists(step) ? Directory.GetDirectories(step).Length + 1 : 1;
        return Directory.CreateDirectory(Path.Combine(step, number.ToString(System.Globalization.CultureInfo.InvariantCulture))).FullName;
    }
}
