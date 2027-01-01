namespace AgentFlowCode.UnitTests.WorkflowDerivation;

using AgentFlowCode.Application.WorkflowDerivation;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.UnitTests.TestDoubles;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the deterministic repo workflow scanner (ADR 0020): skills,
/// guidelines and parseable pipeline definitions map to proposed actions;
/// the draft round-trips through the workflow parser; the empty case
/// produces no draft and a report.
/// </summary>
public sealed class RepoWorkflowScannerTests
{
    [Fact]
    public void Derive_MapsSkillsGuidelinesAndPipelineJobs()
    {
        var scanner = new RepoWorkflowScanner(FixtureFiles());

        var result = scanner.Derive("my-repo");

        result.HasDraft.ShouldBeTrue();
        result.Draft.Id.ShouldBe("my-repo-workflow");
        result.Draft.TriggerKind.ShouldBe("OnTaskCreated");

        // Skills first (frontmatter name), guidelines next.
        result.Draft.Nodes[0].Role.ShouldBe("demo-skill");
        result.Draft.Nodes[0].Harness.ShouldBe("stub");
        result.Draft.Nodes[1].Role.ShouldBe("agents-md");
        result.Draft.Nodes[2].Role.ShouldBe("claude-md");

        // Pipeline jobs in declared order.
        var buildIndex = result.Draft.Nodes.ToList().FindIndex(n => n.Role == "build");
        var testIndex = result.Draft.Nodes.ToList().FindIndex(n => n.Role == "test");
        buildIndex.ShouldBeGreaterThan(0);
        testIndex.ShouldBeGreaterThan(buildIndex);

        // The draft round-trips through the parser (ADR 0020 requirement).
        var model = new WorkflowYamlParser().Parse(WorkflowYamlWriter.Write(result.Draft));
        model.Actions.Count.ShouldBe(result.Draft.Nodes.Count);
    }

    [Fact]
    public void Derive_ReportListsTheContributingFiles()
    {
        var scanner = new RepoWorkflowScanner(FixtureFiles());

        var result = scanner.Derive("my-repo");

        var files = result.Report.Select(e => e.File).ToList();
        files.ShouldContain("my-repo/.claude/skills/demo/SKILL.md");
        files.ShouldContain("my-repo/AGENTS.md");
        files.ShouldContain("my-repo/.github/workflows/ci.yml");

        var skillEntry = result.Report.First(e => e.File.EndsWith("SKILL.md", StringComparison.Ordinal));
        skillEntry.Signal.ShouldBe("skill");
        skillEntry.Strength.ShouldBe("strong");
        skillEntry.ProposedActionId.ShouldBe("demo-skill");

        var jobEntry = result.Report.First(e => e.Signal == "pipeline-job");
        jobEntry.Strength.ShouldBe("strong");
        jobEntry.ProposedActionId.ShouldBe("build");
    }

    [Fact]
    public void Derive_WeakSignalsAreLabeledAndMappedLast()
    {
        var scanner = new RepoWorkflowScanner(FixtureFiles());

        var result = scanner.Derive("my-repo");

        var weak = result.Report.Where(e => e.Strength == "weak").ToList();
        weak.ShouldNotBeEmpty();
        weak.ShouldContain(e => e.Signal == "docs-structure" && e.ProposedActionId == "documentation-review");
        weak.ShouldContain(e => e.Signal == "contributing" && e.ProposedActionId == "contribution-gate");

        // Weak-signal actions come last in the draft.
        result.Draft.Nodes[^1].Id.ShouldBe("contribution-gate");
        result.Draft.Nodes[^2].Id.ShouldBe("documentation-review");
    }

    [Fact]
    public void Derive_WithoutRecognizableMaterial_YieldsEmptyDraftAndReport()
    {
        var files = new Dictionary<string, string>
        {
            ["my-repo/Program.cs"] = "Console.WriteLine(1);",
            ["my-repo/docs/readme.md"] = "# My repo\n\nSome docs.",
        };
        var scanner = new RepoWorkflowScanner(new FakeRepoFileAccess(files));

        var result = scanner.Derive("my-repo");

        result.HasDraft.ShouldBeFalse();
        result.Draft.Nodes.ShouldBeEmpty();
        result.Report.ShouldNotBeEmpty();
        result.Report.ShouldContain(e => e.Signal == "docs-structure" && e.ProposedActionId == null);
    }

    [Fact]
    public void Derive_MissingRepositoryDirectory_IsReported()
    {
        var scanner = new RepoWorkflowScanner(new FakeRepoFileAccess(new Dictionary<string, string>()));

        var result = scanner.Derive("not-there");

        result.HasDraft.ShouldBeFalse();
        result.Report.ShouldContain(e => e.Note != null && e.Note.Contains("not found", StringComparison.Ordinal));
    }

    [Fact]
    public void Derive_UnparseablePipeline_IsReportedWithoutAction()
    {
        var files = new Dictionary<string, string>
        {
            ["my-repo/.github/workflows/broken.yml"] = "jobs: [not, a, mapping]",
        };
        var scanner = new RepoWorkflowScanner(new FakeRepoFileAccess(files));

        var result = scanner.Derive("my-repo");

        result.HasDraft.ShouldBeFalse();
        result.Report.ShouldContain(e =>
            e.Signal == "pipeline-github-actions" && e.ProposedActionId == null);
    }

    [Fact]
    public void Derive_GitlabCiJobs_AreMappedInOrder()
    {
        var files = new Dictionary<string, string>
        {
            ["my-repo/.gitlab-ci.yml"] = """
                stages:
                  - build
                  - test

                build-job:
                  script: dotnet build

                test-job:
                  script: dotnet test
                """,
        };
        var scanner = new RepoWorkflowScanner(new FakeRepoFileAccess(files));

        var result = scanner.Derive("my-repo");

        result.Draft.Nodes.Select(n => n.Role).ShouldBe(["build-job", "test-job"]);
    }

    [Fact]
    public void Derive_BitbucketAndForgejo_FindTheirSteps()
    {
        var files = new Dictionary<string, string>
        {
            ["my-repo/.forgejo/workflows/ci.yml"] = "jobs:\n  lint:\n    runs-on: x\n",
            ["my-repo/bitbucket-pipelines.yml"] = """
                pipelines:
                  default:
                    - step: { name: Build, script: [make] }
                    - parallel:
                        - step: { name: Unit tests, script: [make test] }
                  branches:
                    main:
                      - step: { name: Build, script: [make] }
                      - stage:
                          name: Ship
                          steps:
                            - step: { name: Deploy, script: [make deploy] }
                """,
        };

        var result = new RepoWorkflowScanner(new FakeRepoFileAccess(files)).Derive("my-repo");

        result.Draft.Nodes.Select(n => n.Role).ShouldBe(["lint", "build", "unit-tests", "deploy"]);
    }

    [Fact]
    public void Derive_MoreThanTwelveSignals_TruncatesAndNotes()
    {
        var files = new Dictionary<string, string>();
        for (var i = 0; i < 15; i++)
        {
            files[$"my-repo/.claude/skills/skill-{i:00}/SKILL.md"] = $"---\nname: skill-{i:00}\ndescription: demo\n---\n";
        }

        var scanner = new RepoWorkflowScanner(new FakeRepoFileAccess(files));
        var result = scanner.Derive("my-repo");

        result.Draft.Nodes.Count.ShouldBe(RepoWorkflowScanner.MaxActions);
        result.Report.ShouldContain(e => e.Signal == "limit");
    }

    private static FakeRepoFileAccess FixtureFiles() => new(new Dictionary<string, string>
    {
        ["my-repo/.claude/skills/demo/SKILL.md"] = """
            ---
            name: demo-skill
            description: Demonstrates the skill signal.
            ---

            # Demo skill
            """,
        ["my-repo/AGENTS.md"] = "# Agent guidelines\n\nHow agents work in this repository.",
        ["my-repo/CLAUDE.md"] = "# Claude guidelines\n\nRules for every agent.",
        ["my-repo/.github/workflows/ci.yml"] = """
            name: CI
            on: push
            jobs:
              build:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4
              test:
                runs-on: ubuntu-latest
                steps:
                  - run: dotnet test
            """,
        ["my-repo/docs/adr/0001-test.md"] = "# 0001 - Test\n\n## Decision",
        ["my-repo/CONTRIBUTING.md"] = "# Contributing\n\nBranch naming and so on.",
    });
}
