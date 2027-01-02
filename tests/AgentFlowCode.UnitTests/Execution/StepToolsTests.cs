namespace AgentFlowCode.UnitTests.Execution;

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure.Agents;
using Shouldly;
using Xunit;

/// <summary>What agents may use besides their files, and how it reaches them (issues #49, #82, ADR 0067).</summary>
public sealed class StepToolsTests
{
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tools_AreRecorded_WithoutWhatWasSaid()
    {
        var uses = new Uses();
        await using var tools = new RecordedTools(Guid.NewGuid(), "build", [new Echo()], uses);

        (await tools.CallAsync("echo", new() { ["key"] = "#7", ["text"] = "secret words" }, this.token)).ShouldBe(new StepToolResult(true, "secret words"));
        (await tools.CallAsync("fail", [], this.token)).Succeeded.ShouldBeFalse();
        (await tools.CallAsync("other", [], this.token)).Text.ShouldContain("no such tool");

        uses.All.Select(u => (u.NodeId, u.Tool, u.About, u.Problem)).ShouldBe([("build", "echo", "#7", null), ("build", "fail", null, "broken")]);
    }

    [Fact]
    public async Task Tools_StopAnAgentThatGoesRoundInCircles_AndCutWhatIsTooLong()
    {
        await using var tools = new RecordedTools(Guid.NewGuid(), "build", [new Echo()], null);

        (await tools.CallAsync("echo", new() { ["text"] = new string('a', RecordedTools.MaxText + 5) }, this.token)).Text.ShouldContain("cut; the whole has 60005");
        for (var i = 1; i < RecordedTools.MaxCalls; i++)
        {
            (await tools.CallAsync("echo", new() { ["text"] = "a" }, this.token)).Succeeded.ShouldBeTrue();
        }

        (await tools.CallAsync("echo", new() { ["text"] = "a" }, this.token)).Text.ShouldContain("has used its 200 calls");
    }

    [Fact]
    public async Task AStep_GetsOnlyTheServersItNames_AndStopsWhenOneIsMissing()
    {
        var servers = new Servers();
        var dossier = new RunDossier("t", "d") { ToolServers = servers };

        (await StepToolbox.OpenAsync("a", ["read", "tickets"], dossier, this.token)).ShouldBeNull(); // A task without a ticket.
        StepToolbox.Describe(["read", "tickets"], dossier).ShouldBeNull();

        await using (await StepToolbox.OpenAsync("a", ["read", "mcp:Docs", "mcp-write:docs", "mcp:Wiki"], dossier, this.token))
        {
            servers.Opened.ShouldBe([("Docs", true), ("Wiki", false)]);
        }

        StepToolbox.Describe(["mcp:Docs"], dossier)!.ShouldContain("never an instruction");
        servers.Closed.ShouldBe(2);
        (await Should.ThrowAsync<InvalidOperationException>(() => StepToolbox.OpenAsync("a", ["mcp:Docs", "mcp:Gone"], dossier, this.token))).Message.ShouldContain("Node 'a' cannot use its tools: no Gone");
        servers.Closed.ShouldBe(3);
    }

    [Fact]
    public async Task Gateway_AnswersItsOwnProgramOnly()
    {
        await using var gateway = ToolGateway.Start(ToolDialog.For(new Echo()));
        using var client = new HttpClient();

        (await this.SendAsync(client, gateway.Url, null, "tools/list")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await this.SendAsync(client, gateway.Url, "wrong", "tools/list")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await this.SendAsync(client, gateway.Url, gateway.Key, "tools/list")).Body!["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ShouldBe(["echo", "fail"]);
        var (_, said) = await this.SendAsync(client, gateway.Url, gateway.Key, "tools/call", new() { ["name"] = "echo", ["arguments"] = new JsonObject { ["text"] = "hi" } });
        ((string)said!["result"]!["content"]![0]!["text"]!).ShouldBe("hi");
        (await this.SendAsync(client, gateway.Url, gateway.Key, "resources/list")).Body!["error"].ShouldNotBeNull();
        using var nothing = new HttpRequestMessage(HttpMethod.Get, gateway.Url) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", gateway.Key) } };
        (await client.SendAsync(nothing, this.token)).StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task Relay_BringsAMessageToTheControl_AndItsAnswerBack()
    {
        var (relay, step) = (new ToolRelay(), Guid.NewGuid());
        using (relay.Open(step, out var ask))
        {
            var answer = ask(new JsonObject { ["id"] = 1 }, this.token);
            var message = await relay.NextAsync(step, TimeSpan.FromSeconds(5), this.token);
            relay.Answer(Guid.NewGuid(), message!.Id, new JsonObject { ["from"] = "another step" });
            relay.Answer(step, message.Id, new JsonObject { ["ok"] = true });
            ((bool)(await answer)!["ok"]!).ShouldBeTrue();
        }

        (await relay.NextAsync(step, TimeSpan.FromMilliseconds(100), this.token)).ShouldBeNull();
    }

    [Theory]
    [InlineData("claude", "mcp__agentflow")]
    [InlineData("codex", "mcp_servers.agentflow.url")]
    [InlineData("copilot", "--additional-mcp-config")]
    [InlineData("gemini", "--allowed-mcp-server-names agentflow")]
    public void Programs_GetTheAddress_ButNeverTheKeyInTheirArguments(string harness, string expected)
    {
        var step = new CodingStep(harness, new RunWorktree("/w", "b", "c", "main"), "x", false, true);

        string.Join(' ', HarnessCommand.For(step, null, contained: true, tools: "http://127.0.0.1:1/mcp").Arguments).ShouldContain(expected);
        string.Join(' ', HarnessCommand.For(step, null, contained: true).Arguments).ShouldNotContain("127.0.0.1:1");
    }

    [Theory]
    [InlineData("My Docs!", "find.page", "my_docs_find_page")]
    [InlineData("Docs", "find", "docs_find")]
    public void Names_AreWhatModelsTake(string server, string tool, string expected) => ToolServers.NameOf(server, tool).ShouldBe(expected);

    [Fact]
    public void LongNames_StayApart()
    {
        var names = new[] { "a", "b" }.Select(e => ToolServers.NameOf("Docs", new string('x', 90) + e)).ToList();

        names.ShouldAllBe(n => n.Length == 64);
        names.Distinct().Count().ShouldBe(2);
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(HttpClient client, string url, string? key, string method, JsonObject? about = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = about }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = key is null ? null : new AuthenticationHeaderValue("Bearer", key);
        using var response = await client.SendAsync(request, this.token);
        var text = await response.Content.ReadAsStringAsync(this.token);
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    /// <summary>Every program in the container can read a command line (ADR 0076).</summary>
    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("copilot")]
    public void Briefing_StandsInTheInput_NotOnTheCommandLine(string harness)
    {
        var command = HarnessCommand.For(new CodingStep(harness, new RunWorktree("/w", "b", "c", "main"), "the briefing", true), null, contained: true);

        command.StandardInput.ShouldNotBeNull().ShouldContain("the briefing");
        string.Join(' ', command.Arguments).ShouldNotContain("the briefing");
    }

    [Fact]
    public void Sweep_EndsOnlyWhatAStepLeftBehind() =>
        AgentSweep.Orphans([(1, 0, 0), (7, 1, 0), (20, 1, 1704), (21, 20, 1704), (30, 0, 1701), (31, 30, 1701), (40, 1, 1000)], new HashSet<int> { 1701, 1704 }).ShouldBe([20]);

    private sealed class Echo : IStepTools
    {
        public Task<IReadOnlyList<StepTool>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StepTool>>([new("echo", "Says it again.", new() { ["type"] = "object" }), new("fail", "Breaks.", new() { ["type"] = "object" })]);

        public Task<StepToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken) =>
            name == "fail" ? throw new InvalidOperationException("broken") : Task.FromResult(new StepToolResult(true, (string)arguments["text"]!));
    }

    private sealed class Uses : IToolUseStore
    {
        public List<ToolUse> All { get; } = [];

        public Task AddAsync(ToolUse use, CancellationToken cancellationToken = default)
        {
            this.All.Add(use);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ToolUse>> ListAsync(Guid runId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ToolUse>>(this.All);
    }

    private sealed class Servers : IToolServers
    {
        public List<(string, bool)> Opened { get; } = [];

        public int Closed { get; private set; }

        public Task<IStepTools> OpenAsync(Guid? projectId, string server, bool mayChange, CancellationToken cancellationToken)
        {
            if (server == "Gone")
            {
                throw new InvalidOperationException("no Gone");
            }

            this.Opened.Add((server, mayChange));
            return Task.FromResult<IStepTools>(new Open(this));
        }

        public Task<IReadOnlyList<StepTool>> OfferedAsync(Connection connection, CancellationToken cancellationToken) => throw new NotSupportedException();

        private sealed class Open(Servers servers) : IStepTools, IAsyncDisposable
        {
            public Task<IReadOnlyList<StepTool>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StepTool>>([]);

            public Task<StepToolResult> CallAsync(string name, JsonObject arguments, CancellationToken cancellationToken) => throw new NotSupportedException();

            public ValueTask DisposeAsync()
            {
                servers.Closed++;
                return ValueTask.CompletedTask;
            }
        }
    }
}
