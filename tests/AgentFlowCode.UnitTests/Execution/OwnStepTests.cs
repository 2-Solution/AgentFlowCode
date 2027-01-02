namespace AgentFlowCode.UnitTests.Execution;

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

/// <summary>Step types people made, with real scripts in a real worktree (issue #90, ADR 0066).</summary>
public sealed class OwnStepTests : IDisposable
{
    private const string Changelog = """
        kind: Step
        id: changelog
        title: Write the changelog
        inputs:
          - { name: file, label: File, default: CHANGES.md }
          - { name: size, type: choice, choices: [short, long], required: true }
        results:
          - { name: count, type: number }
          - { name: found, type: yesNo }
        changesFiles: true
        script: |
          echo "a line" > "$INPUT_FILE"
          echo "it's $INPUT_SIZE"
          echo "count=3" >> "$STEP_RESULTS"
          echo "found=yes" >> "$STEP_RESULTS"
        """;

    private readonly string root = Directory.CreateTempSubdirectory("afc-own-").FullName;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly CodingAgents agents;
    private readonly Model model = new();

    public OwnStepTests()
    {
        Directory.CreateDirectory(this.Repo);
        this.Git("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(this.Repo, "a.txt"), "start\n");
        this.Git("add", "-A");
        this.Git("-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "start");
        this.agents = new CodingAgents(
            Options.Create(new CodingAgentOptions { Enabled = true, WorktreeRoot = Path.Combine(this.root, "trees"), HomeRoot = Path.Combine(this.root, "homes"), CloneRoot = Path.Combine(this.root, "clones") }),
            NullLogger<CodingAgents>.Instance);
    }

    private string Repo => Path.Combine(this.root, "repo");

    public void Dispose() => OwnFiles.DeleteFolder(this.root);

    [Fact]
    public async Task Trial_RunsTheScript_AndLeavesNothing()
    {
        var result = await this.TryAsync(Changelog, new() { ["size"] = "long" });

        result.Passed.ShouldBeTrue(result.Output);
        result.Output.ShouldBe("it's long");
        result.Results.ShouldBe(new Dictionary<string, string> { ["count"] = "3", ["found"] = "true" }, ignoreOrder: true);
        result.Changes.ShouldContain("CHANGES.md");
        result.Changes.ShouldNotContain(".agentflow-step");
        Directory.GetFileSystemEntries(Path.Combine(this.root, "trees")).ShouldBeEmpty();
        Directory.GetFileSystemEntries(Path.Combine(this.root, "clones")).Where(d => d.EndsWith(".git", StringComparison.Ordinal) && Path.GetFileName(d).Length == 16).ShouldBeEmpty();
        this.Git("branch", "--list", "agentflow/*").ShouldBeEmpty();
        File.Exists(Path.Combine(this.Repo, "CHANGES.md")).ShouldBeFalse();
    }

    [Fact]
    public async Task Script_OfAnotherLanguage_AndOneThatFails()
    {
        (await this.TryAsync("kind: Step\nid: a\nscript: |\n  #!/usr/bin/env bash\n  [[ -n $BASH_VERSION ]] && echo bash", [])).Output.ShouldBe("bash");

        // Without a word of its own a script ends at the first command that fails.
        var failed = await this.TryAsync("kind: Step\nid: a\nscript: |\n  echo before\n  false\n  echo after", []);

        failed.Passed.ShouldBeFalse();
        failed.Output.ShouldContain("before");
        failed.Output.ShouldNotContain("after");
    }

    [Fact]
    public async Task Values_AreData_NeverPartOfTheScript()
    {
        var result = await this.TryAsync("kind: Step\nid: a\ninputs: [{ name: text }]\nscript: echo \"$INPUT_TEXT\"", new() { ["text"] = "'; touch stolen; $(touch stolen) `touch stolen` \"" });

        result.Output.ShouldBe("'; touch stolen; $(touch stolen) `touch stolen` \"");
        result.Changes.ShouldNotContain("stolen");
    }

    [Fact]
    public async Task Keys_GetToTheScript_AndNeverIntoItsOutput()
    {
        Environment.SetEnvironmentVariable("STEP_TEST_TOKEN", "very-secret-value");
        Environment.SetEnvironmentVariable("AFC_TEST_OTHER", "other");
        var result = await this.TryAsync("kind: Step\nid: a\nkeys: [STEP_TEST_TOKEN]\nscript: |\n  echo \"[$STEP_TEST_TOKEN] [$AFC_TEST_OTHER] ${#STEP_TEST_TOKEN}\"", []);
        result.Output.ShouldBe("[***] [] 17");

        var missing = await this.TryAsync("kind: Step\nid: a\nscript: echo \"[$STEP_TEST_TOKEN]\"", []);
        missing.Output.ShouldBe("[]");
        (await Should.ThrowAsync<InvalidOperationException>(() => this.TryAsync("kind: Step\nid: a\nkeys: [STEP_NOT_THERE]\nscript: echo", []))).Message.ShouldContain("STEP_NOT_THERE");
    }

    [Fact]
    public async Task Model_IsAskedAboutTheOutput_AndItsAnswerIsChecked()
    {
        const string yaml = """
            kind: Step
            id: rate
            inputs: [{ name: what, default: risk }]
            results: [{ name: risk, type: number }, { name: why }]
            script: cat a.txt
            ask: Rate the {what} from 1 to 5.
            after: echo "$RESULT_RISK because $RESULT_WHY"
            """;
        this.model.Answers.Enqueue("""{ "risk": "high", "why": "x" }""");
        this.model.Answers.Enqueue("""Here it is: { "risk": 4, "why": "it's new" }""");

        var result = await this.TryAsync(yaml, []);

        result.Output.ShouldBe("4 because it's new");
        result.Results["risk"].ShouldBe("4");
        this.model.Asked[0].ShouldContain("Rate the risk from 1 to 5.");
        this.model.Asked[0].ShouldContain("start");
        this.model.Asked[1].ShouldContain("risk (number)");
    }

    [Fact]
    public async Task Run_CommitsWhatItChanged_AndLaterStepsUseItsResults()
    {
        const string flow = """
            kind: Workflow
            id: own
            title: Own
            trigger:
              kind: OnTaskCreated
            actions:
              - { kind: Step, id: log, uses: changelog@2, with: { size: short } }
              - { kind: Decision, id: which, cases: [{ when: result, is: log.count=3.0, to: more }], next: END }
              - { kind: Step, id: more, uses: changelog@2, with: { size: short, file: "more-${log.count}.md" } }
            """;
        var changelog = StepDefinition.Parse(Changelog);
        var dossier = new RunDossier("Title", "Text")
        {
            Repository = new RunRepository(Guid.NewGuid(), this.Repo, "main"),
            StepTypes = new Dictionary<string, StepDefinition> { ["changelog@2"] = changelog },
        };
        var factory = new MafWorkflowFactory(this.model, null, this.agents);

        await using var run = await InProcessExecution.RunStreamingAsync(factory.Build(new WorkflowYamlParser().Parse(flow), null, dossier), new FlowMessage("start", "Text"), cancellationToken: this.token);
        await foreach (var e in run.WatchStreamAsync(this.token))
        {
            (e as ExecutorFailedEvent)?.Data?.ToString().ShouldBeNull();
        }

        var worktree = await this.agents.OpenWorktreeAsync(dossier.Repository!, this.token);
        (await this.agents.ChangedFilesAsync(worktree, this.token)).Select(f => f.Path).ShouldBe(["CHANGES.md", "more-3.md"], ignoreOrder: true);
        dossier.StepResults["log.count"].ShouldBe("3");
    }

    private Task<StepTrialResult> TryAsync(string yaml, Dictionary<string, string> with) =>
        new StepTrial(this.agents, this.model, this.model).RunAsync(StepDefinition.Parse(yaml), with, new RunRepository(Guid.NewGuid(), this.Repo, "main"), this.token);

    private string Git(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = this.Repo, RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
        return output;
    }

    /// <summary>An inference server that answers what it was told to.</summary>
    private sealed class Model : HttpMessageHandler, IInferenceSystemRegistry, IInferenceClientFactory
    {
        private readonly InferenceSystem server = new() { Name = "test", Type = "openai-compatible", BaseUrl = "http://model.invalid/v1/", DefaultModel = "m", IsDefault = true };

        public Queue<string> Answers { get; } = [];

        public List<string> Asked { get; } = [];

        public HttpClient Create(InferenceSystem system) => new(this, disposeHandler: false) { BaseAddress = new Uri(system.BaseUrl) };

        public Task<IReadOnlyDictionary<string, InferenceSystem>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, InferenceSystem>>(new Dictionary<string, InferenceSystem> { ["test"] = this.server });

        public Task<InferenceSystem?> GetDefaultAsync(CancellationToken cancellationToken = default) => Task.FromResult<InferenceSystem?>(this.server);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var asked = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            this.Asked.Add(string.Join('\n', asked.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString())));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content = this.Answers.Dequeue() } } } })),
            };
        }
    }
}
