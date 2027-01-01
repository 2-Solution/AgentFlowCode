namespace AgentFlowCode.Application.WorkflowDerivation;

using System.Text.RegularExpressions;
using AgentFlowCode.Application.WorkflowModeling;
using YamlDotNet.RepresentationModel;

/// <summary>
/// Deterministic heuristic scanner that derives a workflow draft from a
/// repository directory (ADR 0020, user decision: heuristic first, LLM
/// refinement optional). It only maps what is confidently recognizable —
/// well-known agent-guideline files, pipeline definitions with parseable
/// job/stage structure and clear structural hints. Everything is reported;
/// nothing is guessed beyond the recognized files.
/// </summary>
/// <remarks>
/// Signal order in the draft: agent guidelines first (they describe the
/// working roles), then the pipeline stages in their declared order, then
/// the weak structural signals. The report records the file behind every
/// proposed action.
/// </remarks>
public sealed partial class RepoWorkflowScanner(IRepoFileAccess files)
{
    /// <summary>Maximum number of actions in a draft; more signals are truncated deterministically.</summary>
    public const int MaxActions = 12;

    private static readonly string[] WellKnownGuidelineFiles =
    [
        "AGENTS.md",
        "CLAUDE.md",
    ];

    // Top-level .gitlab-ci.yml keys that are keywords, not jobs.
    private static readonly HashSet<string> GitlabReservedKeys = new(StringComparer.Ordinal)
    {
        "stages", "image", "services", "variables", "before_script", "after_script",
        "cache", "workflow", "include", "default", "pages:deploy",
    };

    public WorkflowDerivationResult Derive(string repoRelativePath)
    {
        var report = new List<WorkflowDerivationReportEntry>();
        var proposals = new List<ProposedAction>();

        if (!files.DirectoryExists(repoRelativePath))
        {
            report.Add(new WorkflowDerivationReportEntry(
                repoRelativePath, "repository", "weak", null, null,
                "Repository directory not found below the configured root; nothing was scanned."));
            return this.Build(repoRelativePath, proposals, report);
        }

        this.ScanSkills(repoRelativePath, proposals, report);
        this.ScanGuidelines(repoRelativePath, proposals, report);
        this.ScanCursorRules(repoRelativePath, proposals, report);
        this.ScanGithubWorkflows(repoRelativePath, proposals, report);
        this.ScanAzurePipelines(repoRelativePath, proposals, report);
        this.ScanGitlabCi(repoRelativePath, proposals, report);
        this.ScanBitbucketPipelines(repoRelativePath, proposals, report);
        this.ScanJenkinsfile(repoRelativePath, report);
        this.ScanAzureDevOpsDirectory(repoRelativePath, report);
        this.ScanWeakSignals(repoRelativePath, proposals, report);

        return this.Build(repoRelativePath, proposals, report);
    }

    // ------------------------------------------------------------ skills

    private void ScanSkills(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        var skillsDir = $"{repo}/.claude/skills";
        if (!files.DirectoryExists(skillsDir))
        {
            return;
        }

        foreach (var skill in files.ListDirectories(skillsDir))
        {
            var file = $"{skillsDir}/{skill}/SKILL.md";
            var text = files.ReadTextFile(file);
            if (text is null)
            {
                continue;
            }

            var (name, _) = ParseFrontmatter(text);
            var role = SanitizeId(name is not null ? name : skill);
            var proposal = new ProposedAction(
                role, Humanize(name is not null ? name : skill), role);
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                file, "skill", "strong", proposal.Id, proposal.Title,
                $"Skill directory '.claude/skills/{skill}' proposes an agent action (frontmatter name: '{name ?? skill}')."));
        }
    }

    // -------------------------------------------------------- guidelines

    private void ScanGuidelines(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        foreach (var name in WellKnownGuidelineFiles)
        {
            var file = $"{repo}/{name}";
            var text = files.ReadTextFile(file);
            if (text is null)
            {
                continue;
            }

            var title = FirstHeading(text) ?? Humanize(PathName(file));
            var role = SanitizeId(PathName(file));
            var proposal = new ProposedAction(role, title, role);
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                file, "guideline", "strong", proposal.Id, proposal.Title,
                "Well-known agent guideline file proposes an agent action."));
        }
    }

    private void ScanCursorRules(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        var rulesDir = $"{repo}/.cursor/rules";
        if (!files.DirectoryExists(rulesDir))
        {
            return;
        }

        foreach (var name in files.ListFiles(rulesDir, "*.mdc", allDirectories: false)
                     .Concat(files.ListFiles(rulesDir, "*.md", allDirectories: false)))
        {
            var file = $"{rulesDir}/{name}";
            var stem = PathName(file);
            var role = SanitizeId(stem);
            var proposal = new ProposedAction(role, Humanize(stem), role);
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                file, "guideline", "strong", proposal.Id, proposal.Title,
                "Cursor rule file proposes an agent action."));
        }
    }

    // -------------------------------------------------------- pipelines

    private void ScanGithubWorkflows(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        // Gitea and Forgejo run the same format, from their own directory.
        foreach (var dir in new[] { ".github", ".gitea", ".forgejo" }.Select(d => $"{repo}/{d}/workflows").Where(files.DirectoryExists))
        foreach (var name in files.ListFiles(dir, "*.yml", allDirectories: false)
                     .Concat(files.ListFiles(dir, "*.yaml", allDirectories: false)))
        {
            var file = $"{dir}/{name}";
            var text = files.ReadTextFile(file);
            if (text is null)
            {
                continue;
            }

            var jobs = YamlMappingKeys(text, "jobs");
            if (jobs is not { Count: > 0 })
            {
                report.Add(new WorkflowDerivationReportEntry(
                    file, "pipeline-github-actions", "strong", null, null,
                    "GitHub Actions workflow recognized but no parseable jobs section; nothing proposed."));
                continue;
            }

            foreach (var job in jobs)
            {
                var role = SanitizeId(job);
                if (role.Length == 0)
                {
                    continue;
                }

                var proposal = new ProposedAction(role, Humanize(job), role);
                proposals.Add(proposal);
                report.Add(new WorkflowDerivationReportEntry(
                    file, "pipeline-job", "strong", proposal.Id, proposal.Title,
                    $"GitHub Actions job '{job}' proposes a pipeline stage (order as declared)."));
            }
        }
    }

    private void ScanAzurePipelines(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        var file = $"{repo}/azure-pipelines.yml";
        var text = files.ReadTextFile(file);
        if (text is null)
        {
            return;
        }

        var names = YamlSequenceScalars(text, "stages", "stage")
            .Concat(YamlSequenceScalars(text, "jobs", "job"))
            .ToList();
        if (names.Count == 0)
        {
            report.Add(new WorkflowDerivationReportEntry(
                file, "pipeline-azure-pipelines", "strong", null, null,
                "Azure Pipelines definition recognized but no parseable stages/jobs; nothing proposed."));
            return;
        }

        foreach (var name in names)
        {
            var role = SanitizeId(name);
            if (role.Length == 0)
            {
                continue;
            }

            var proposal = new ProposedAction(role, Humanize(name), role);
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                file, "pipeline-stage", "strong", proposal.Id, proposal.Title,
                $"Azure Pipelines stage/job '{name}' proposes a pipeline stage (order as declared)."));
        }
    }

    private void ScanGitlabCi(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        var file = $"{repo}/.gitlab-ci.yml";
        var text = files.ReadTextFile(file);
        if (text is null)
        {
            return;
        }

        var keys = YamlTopLevelKeys(text);
        if (keys is null)
        {
            report.Add(new WorkflowDerivationReportEntry(
                file, "pipeline-gitlab-ci", "strong", null, null,
                "GitLab CI definition recognized but not parseable; nothing proposed."));
            return;
        }

        var jobs = keys.Where(k => !GitlabReservedKeys.Contains(k)).ToList();
        foreach (var job in jobs)
        {
            var role = SanitizeId(job);
            if (role.Length == 0)
            {
                continue;
            }

            var proposal = new ProposedAction(role, Humanize(job), role);
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                file, "pipeline-job", "strong", proposal.Id, proposal.Title,
                $"GitLab CI job '{job}' proposes a pipeline stage (order as declared)."));
        }
    }

    private void ScanBitbucketPipelines(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        var file = $"{repo}/bitbucket-pipelines.yml";
        if (files.ReadTextFile(file) is not { } text)
        {
            return;
        }

        var names = BitbucketSteps(text);
        if (names.Count == 0)
        {
            report.Add(new WorkflowDerivationReportEntry(
                file, "pipeline-bitbucket", "strong", null, null,
                "Bitbucket Pipelines definition recognized but no named steps found; nothing proposed."));
        }

        foreach (var name in names.Where(n => SanitizeId(n).Length > 0))
        {
            var proposal = new ProposedAction(SanitizeId(name), Humanize(name), SanitizeId(name));
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                file, "pipeline-job", "strong", proposal.Id, proposal.Title,
                $"Bitbucket step '{name}' proposes a pipeline stage (order as declared)."));
        }
    }

    private void ScanJenkinsfile(string repo, List<WorkflowDerivationReportEntry> report)
    {
        var file = $"{repo}/Jenkinsfile";
        if (files.ReadTextFile(file) is null)
        {
            return;
        }

        // A Jenkinsfile is Groovy code; its stages are not reliably
        // extractable with a structural parse, so it is only reported.
        report.Add(new WorkflowDerivationReportEntry(
            file, "pipeline-jenkins", "strong", null, null,
            "Jenkinsfile recognized; Groovy stages are not extractable deterministically, nothing proposed."));
    }

    private void ScanAzureDevOpsDirectory(string repo, List<WorkflowDerivationReportEntry> report)
    {
        if (!files.DirectoryExists($"{repo}/.azuredevops"))
        {
            return;
        }

        report.Add(new WorkflowDerivationReportEntry(
            $"{repo}/.azuredevops", "pipeline-azure-devops", "strong", null, null,
            "Azure DevOps extension directory recognized; its manifests carry no pipeline stage order, nothing proposed."));
    }

    // ------------------------------------------------------ weak signals

    private void ScanWeakSignals(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        if (files.DirectoryExists($"{repo}/docs/adr")
            || files.ListFiles($"{repo}/docs", "*.md", allDirectories: false).Any(f => PathName(f).Equals("adr", StringComparison.OrdinalIgnoreCase)))
        {
            var proposal = new ProposedAction("documentation-review", "Documentation review", "documentation-reviewer");
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                $"{repo}/docs/adr", "docs-structure", "weak", proposal.Id, proposal.Title,
                "ADR documentation found: weak signal for a documentation review stage at the end."));
        }
        else if (files.DirectoryExists($"{repo}/docs"))
        {
            report.Add(new WorkflowDerivationReportEntry(
                $"{repo}/docs", "docs-structure", "weak", null, null,
                "docs directory found without ADR content; no stage proposed."));
        }

        if (files.ReadTextFile($"{repo}/CONTRIBUTING.md") is not null)
        {
            var proposal = new ProposedAction("contribution-gate", "Contribution gate", "contribution-gate");
            proposals.Add(proposal);
            report.Add(new WorkflowDerivationReportEntry(
                $"{repo}/CONTRIBUTING.md", "contributing", "weak", proposal.Id, proposal.Title,
                "CONTRIBUTING.md found: weak signal for a contribution gate stage."));
        }
    }

    // ------------------------------------------------------------ build

    private WorkflowDerivationResult Build(
        string repo, List<ProposedAction> proposals, List<WorkflowDerivationReportEntry> report)
    {
        var repoName = PathName(repo);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nodes = new List<WorkflowNodeSpec>();

        foreach (var proposal in proposals)
        {
            if (nodes.Count >= MaxActions)
            {
                report.Add(new WorkflowDerivationReportEntry(
                    repo, "limit", "weak", null, null,
                    $"Draft capped at {MaxActions} actions; further signals were not mapped."));
                break;
            }

            var id = proposal.Id;
            var suffix = 2;
            while (!used.Add(id))
            {
                id = $"{proposal.Id}-{suffix++}";
            }

            nodes.Add(new WorkflowNodeSpec(id, proposal.Title, id, proposal.Role, "stub", null, null));
        }

        var spec = new WorkflowSpec(
            id: $"{SanitizeId(repoName)}-workflow",
            title: $"Derived workflow: {repoName}",
            description: "Draft derived deterministically from the repository's agent guidelines and pipeline definitions (ADR 0020).",
            triggerKind: "OnTaskCreated",
            inferenceDefault: null,
            nodes: nodes);

        return new WorkflowDerivationResult(spec, report);
    }

    // ----------------------------------------------------------- helpers

    /// <summary>Parses the YAML frontmatter of a markdown file for name and description scalars.</summary>
    private static (string? Name, string? Description) ParseFrontmatter(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != "---")
        {
            return (null, null);
        }

        string? name = null;
        string? description = null;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Trim() == "---")
            {
                break;
            }

            name ??= MatchScalar(line, "name");
            description ??= MatchScalar(line, "description");
        }

        return (name, description);
    }

    private static string? MatchScalar(string line, string key)
    {
        var match = FrontmatterScalar().Match(line);
        return match.Success && match.Groups[1].Value == key ? match.Groups[2].Value.Trim() : null;
    }

    private static string? FirstHeading(string markdown)
    {
        foreach (var line in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.StartsWith("# ", StringComparison.Ordinal) && line.Length > 2)
            {
                return line[2..].Trim();
            }
        }

        return null;
    }

    private static string PathName(string path)
    {
        var trimmed = path.TrimEnd('/');
        var index = trimmed.LastIndexOf('/');
        return index >= 0 ? trimmed[(index + 1)..] : trimmed;
    }

    private static string SanitizeId(string raw)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in raw.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (ch is '-' or '_' or '.' or ' ')
            {
                sb.Append('-');
            }
        }

        var id = sb.ToString().Trim('-');
        while (id.Contains("--"))
        {
            id = id.Replace("--", "-");
        }

        return id;
    }

    private static string Humanize(string raw) =>
        raw.Replace('_', ' ').Replace('-', ' ').Trim();

    /// <summary>
    /// Returns the keys of a top-level mapping entry in document order
    /// (e.g. the job names of a GitHub workflow), or null when the file is
    /// not parseable YAML or has no such mapping.
    /// </summary>
    private static List<string>? YamlMappingKeys(string yaml, string key)
    {
        if (!TryLoadYaml(yaml, out var root))
        {
            return null;
        }

        if (root.Children.FirstOrDefault(c => KeyIs(c.Key, key)).Value is not YamlMappingNode mapping)
        {
            return null;
        }

        return mapping.Children.Select(c => ((YamlScalarNode)c.Key).Value).ToList();
    }

    /// <summary>Returns the top-level mapping keys of a YAML document in order.</summary>
    private static List<string>? YamlTopLevelKeys(string yaml)
    {
        if (!TryLoadYaml(yaml, out var root))
        {
            return null;
        }

        return root.Children.Select(c => ((YamlScalarNode)c.Key).Value).ToList();
    }

    /// <summary>
    /// Returns the values of <paramref name="scalarKey"/> of each item of a
    /// top-level sequence in order (e.g. stage names of an Azure pipeline).
    /// </summary>
    private static List<string> YamlSequenceScalars(string yaml, string sequenceKey, string scalarKey)
    {
        if (!TryLoadYaml(yaml, out var root)
            || root.Children.FirstOrDefault(c => KeyIs(c.Key, sequenceKey)).Value is not YamlSequenceNode sequence)
        {
            return [];
        }

        var names = new List<string>();
        foreach (var item in sequence.Children.OfType<YamlMappingNode>())
        {
            var value = item.Children.FirstOrDefault(c => KeyIs(c.Key, scalarKey)).Value;
            if (value is YamlScalarNode scalar && !string.IsNullOrWhiteSpace(scalar.Value))
            {
                names.Add(scalar.Value!);
            }
        }

        return names;
    }

    /// <summary>The names of all steps, whichever branch, stage or parallel block they stand in, each once.</summary>
    private static List<string> BitbucketSteps(string yaml)
    {
        static IEnumerable<string> Steps(YamlNode node) => node switch
        {
            YamlMappingNode map => map.Children.SelectMany(c => KeyIs(c.Key, "step") && c.Value is YamlMappingNode step
                ? step.Children.Where(s => KeyIs(s.Key, "name")).Select(s => (s.Value as YamlScalarNode)?.Value).OfType<string>()
                : Steps(c.Value)),
            YamlSequenceNode list => list.Children.SelectMany(Steps),
            _ => [],
        };
        return TryLoadYaml(yaml, out var root) && root.Children.FirstOrDefault(c => KeyIs(c.Key, "pipelines")).Value is { } pipelines
            ? [.. Steps(pipelines).Distinct(StringComparer.Ordinal)] : [];
    }

    private static bool TryLoadYaml(string yaml, out YamlMappingNode root)
    {
        root = new YamlMappingNode();
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode mapping)
            {
                return false;
            }

            root = mapping;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool KeyIs(YamlNode node, string key) =>
        node is YamlScalarNode scalar && string.Equals(scalar.Value, key, StringComparison.Ordinal);

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9_-]*):\s*(.*)$")]
    private static partial Regex FrontmatterScalar();

    private sealed record ProposedAction(string Id, string Title, string Role);
}
